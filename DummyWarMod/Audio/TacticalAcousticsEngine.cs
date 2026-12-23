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
    /// Stripped-API-safe Tactical Spatial Acoustics &amp; Priority Audio Engine (v3):
    /// Because UnityEngine.AudioReverbFilter, reverbZoneMix, and OnAudioFilterRead are stripped in DummyWar's
    /// UnityEngine.AudioModule.dll, this engine delivers true multi-environment acoustics using 100% intact
    /// AudioSource + AudioLowPassFilter + real drop-in WAV banks (Audio\SFX\*) + sculpted physical fallbacks:
    /// 1. 6-environment acoustic tails (Room, Corridor, OpenField, Forest, Trench, Urban) with distance-scaled wet mix
    ///    and burst-tail smart ducking (1st shot = full tail, rapid auto = crisp ducked tails).
    /// 2. Outdoor wall slapback echoes (raycast in shot direction -> delayed LPF reflection at 2*d / 343s).
    /// 3. Speed-of-sound distant deep gun booms (> 28m) and close mechanical bolt carrier layer (<= 14m).
    /// 4. 10-material bullet impacts (Concrete, Brick, Wood, Metal, Dirt, Water, Glass, Flesh, Helmet, ArmorPlate).
    /// 5. Delayed floor-aware brass/steel shell casing multi-bounce drops (0.36..0.72s after firing).
    /// 6. 3-layer explosions (close shockwave + delayed debris/shrapnel + speed-of-sound thunder; 0% tinnitus!).
    /// 7. Dynamic priority bus limiter protecting Voices &amp; close combat when 50+ bots fire simultaneously.
    /// </summary>
    public sealed class TacticalAcousticsEngine : MonoBehaviour
    {
        public static TacticalAcousticsEngine Instance { get; private set; }
        public static string SfxRootDir;

        private const int PoolSize = 14;
        private const int MaxPending = 48;
        private const int SampleRate = 22050;
        private const int WallEchoMask = ~((1 << 2) | (1 << 8) | (1 << 29));
        private static readonly AnimationCurve FlatOneCurve = AnimationCurve.Constant(0f, 1f, 1f);
        private uint audioRngState = 0x9E3779B9u;

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        private static bool IsFinite(Vector3 v) => IsFinite(v.x) && IsFinite(v.y) && IsFinite(v.z);

        private float NextAudioFloat()
        {
            audioRngState = audioRngState * 1664525u + 1013904223u;
            return (audioRngState >> 8) * (1f / 16777216f);
        }

        private float AudioRange(float min, float max) => min + (max - min) * NextAudioFloat();

        private sealed class VoiceSlot
        {
            public GameObject Go;
            public AudioSource Source;
            public AudioLowPassFilter LowPass;
            public AudioBusPriority Priority;
            public float BaseGain;
            public float EndsAt;
            public float LastCutoffHz;
        }

        private struct ScheduledSound
        {
            public bool Active;
            public float PlayAt;
            public AudioClip Clip;
            public Vector3 WorldPos;
            public float Gain;
            public float Pitch;
            public float CutoffHz;
            public float SpatialBlend;
            public AudioBusPriority Priority;
        }

        private struct ShooterBurstState
        {
            public float LastShotTime;
            public int ConsecutiveShots;
        }

        private readonly List<VoiceSlot> pool = new List<VoiceSlot>(PoolSize);
        private readonly ScheduledSound[] pending = new ScheduledSound[MaxPending];
        private readonly Dictionary<string, List<AudioClip>> externalBanks = new Dictionary<string, List<AudioClip>>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<int, ShooterBurstState> shooterBursts = new Dictionary<int, ShooterBurstState>(128);
        private readonly List<AudioClip> ownedProceduralClips = new List<AudioClip>(48);

        // Fallback sculpted banks (overridden automatically whenever drop-in WAVs exist in Audio\SFX\!)
        private readonly AudioClip[] tailByEnv = new AudioClip[6];
        private AudioClip[] distantHeavyClips;
        private AudioClip[] distantRifleClips;
        private AudioClip[] distantPistolClips;
        private AudioClip[] boltRifleClips;
        private AudioClip[] boltPistolClips;
        private AudioClip[] boltSniperClips;
        private readonly AudioClip[] impactByMaterial = new AudioClip[10];
        private AudioClip[] casingMetalClips;
        private AudioClip[] casingConcreteClips;
        private AudioClip[] casingWoodClips;
        private AudioClip[] casingDirtClips;
        private AudioClip[] casingWaterClips;
        private AudioClip expCloseClip;
        private AudioClip expDebrisClip;
        private AudioClip expDistantClip;

        private int variantCounter;
        private readonly SoundEventWindow explosions = new SoundEventWindow(3, 0.09f, 1.2f);
        private readonly SoundEventWindow impacts = new SoundEventWindow(4, 0.032f, 0.48f);
        private readonly SoundEventWindow casings = new SoundEventWindow(3, 0.045f, 0.45f);
        private static readonly string[] ImpactKeys = Array.ConvertAll(
            (ImpactSurfaceKind[])Enum.GetValues(typeof(ImpactSurfaceKind)), value => "impact_" + value.ToString().ToLowerInvariant());

        private static SimVec3 Position(Vector3 point) => new SimVec3(point.x, point.y, point.z);

        public int ExternalSfxClipCount { get; private set; }
        public float LastShotAiHearingRadiusM { get; private set; }
        private static bool IsHeadless => DummyWarMod.TestLab.TestLabConfig.IsHeadless || Application.isBatchMode;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            SceneManager.sceneLoaded += OnSceneLoaded;
            if (!IsHeadless)
            {
                BuildVoicePool();
                LoadExternalSfxBanks();
                BuildProceduralFallbacks();
            }
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            foreach (var kv in externalBanks)
            {
                for (int i = 0; i < kv.Value.Count; i++)
                    if (kv.Value[i] != null) Destroy(kv.Value[i]);
            }
            externalBanks.Clear();
            for (int i = 0; i < ownedProceduralClips.Count; i++)
                if (ownedProceduralClips[i] != null) Destroy(ownedProceduralClips[i]);
            ownedProceduralClips.Clear();
            for (int i = 0; i < pending.Length; i++)
            {
                pending[i].Active = false;
                pending[i].Clip = null;
            }
            for (int i = 0; i < pool.Count; i++)
            {
                if (pool[i] != null && pool[i].Source != null)
                {
                    pool[i].Source.Stop();
                    pool[i].Source.clip = null;
                }
            }
            pool.Clear();
            shooterBursts.Clear();
            if (Instance == this) Instance = null;
        }

        private void OnSceneLoaded(Scene s, LoadSceneMode mode)
        {
            shooterBursts.Clear();
            impacts.Clear();
            foregroundUntil = 0f;
            explosions.Clear();
            casings.Clear();
            for (int i = 0; i < pending.Length; i++)
            {
                pending[i].Active = false;
                pending[i].Clip = null;
            }
            for (int i = 0; i < pool.Count; i++)
            {
                if (pool[i].Source != null)
                {
                    if (pool[i].Source.isPlaying) pool[i].Source.Stop();
                    pool[i].Source.clip = null;
                }
                pool[i].EndsAt = 0f;
            }
        }

        private void BuildVoicePool()
        {
            for (int i = 0; i < PoolSize; i++)
            {
                var go = new GameObject("DW_TacAudioVoice_" + i);
                go.transform.SetParent(transform, false);
                var src = go.AddComponent<AudioSource>();
                src.playOnAwake = false;
                src.loop = false;
                src.spatialBlend = 1.0f;
                src.dopplerLevel = 0f;
                src.rolloffMode = AudioRolloffMode.Custom;
                src.SetCustomCurve(AudioSourceCurveType.CustomRolloff, FlatOneCurve);
                src.minDistance = 1f;
                src.maxDistance = 400f;

                var lp = go.AddComponent<AudioLowPassFilter>();
                lp.cutoffFrequency = 22000f;
                lp.enabled = true; // Keep FMOD DSP attached permanently (never toggle .enabled per shot!)

                pool.Add(new VoiceSlot
                {
                    Go = go,
                    Source = src,
                    LowPass = lp,
                    LastCutoffHz = 22000f
                });
            }
        }

        private void LoadExternalSfxBanks()
        {
            externalBanks.Clear();
            if (string.IsNullOrEmpty(SfxRootDir) || !Directory.Exists(SfxRootDir)) return;
            int loaded = 0;
            try
            {
                string[] files = Directory.GetFiles(SfxRootDir, "*.wav", SearchOption.AllDirectories);
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < files.Length; i++)
                {
                    string f = files[i];
                    string name = Path.GetFileNameWithoutExtension(f);
                    int us = name.LastIndexOf('_');
                    string bank = us > 0 ? name.Substring(0, us) : name;
                    AudioClip clip = WavLoader.LoadFromFile(f, name);
                    if (clip == null) continue;
                    if (!externalBanks.TryGetValue(bank, out List<AudioClip> list))
                    {
                        list = new List<AudioClip>(4);
                        externalBanks[bank] = list;
                    }
                    list.Add(clip);
                    loaded++;
                }
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("TacticalAcoustics.LoadExternalSfx", ex);
            }
            ExternalSfxClipCount = loaded;
            if (loaded > 0)
            {
                Plugin.Log?.LogInfo($"[TacticalAudio] Loaded {loaded} external SFX WAVs across {externalBanks.Count} banks from Audio\\SFX.");
                WeaponAudioManager.RefreshExternalMechanicCues();
            }
        }

        public AudioClip PickExternalBankClip(string bankKey, int variantSeed)
        {
            if (string.IsNullOrEmpty(bankKey)) return null;
            if (externalBanks.TryGetValue(bankKey, out List<AudioClip> list) && list.Count > 0)
            {
                return list[Math.Abs(variantSeed) % list.Count];
            }
            return null;
        }

        private float foregroundUntil;

        internal void ProtectCue() => foregroundUntil = Time.time + 0.19f;

        private void Update()
        {
            if (IsHeadless || pool.Count == 0) return;
            if (GameMenu.Blocking || Time.timeScale <= 0.005f) return;

            float now = Time.time;

            // 1. Dispatch due speed-of-sound delayed tails, distant booms, wall echoes, casing bounces & debris
            for (int i = 0; i < pending.Length; i++)
            {
                if (pending[i].Active && now >= pending[i].PlayAt)
                {
                    ScheduledSound s = pending[i];
                    pending[i].Active = false;
                    PlayImmediate(s.Clip, s.WorldPos, s.Gain, s.Pitch, s.CutoffHz, s.SpatialBlend, s.Priority);
                }
            }

            // 2. Priority master headroom limiter across active pool voices (replaces stripped OnAudioFilterRead cleanly!)
            float activeEnergy = 0f;
            for (int i = 0; i < pool.Count; i++)
            {
                VoiceSlot v = pool[i];
                if (v.Source != null && v.Source.isPlaying)
                    activeEnergy += v.BaseGain;
            }

            float fxVol = IsFinite(GameSettings.EffectsVolume) ? Mathf.Clamp01(GameSettings.EffectsVolume) : 1f;
            for (int i = 0; i < pool.Count; i++)
            {
                VoiceSlot v = pool[i];
                if (v.Source == null || !v.Source.isPlaying) continue;
                float mult = TacticalAudioModel.ComputePriorityBusGainMultiplier(v.Priority, activeEnergy, 0, 0);
                mult *= CombatSoundMix.MaskingGain(v.Priority, foregroundUntil - now);
                if (!IsFinite(mult)) mult = 0f;
                float baseGain = IsFinite(v.BaseGain) ? v.BaseGain : 0f;
                v.Source.volume = Mathf.Clamp01(baseGain * mult * fxVol);
            }
        }

        // =========================================================================
        //  PUBLIC PLAYBACK ENTRYPOINTS (GUNSHOT LAYERS, IMPACTS, CASINGS, EXPLOSIONS)
        // =========================================================================

        public void OnGunshotFired(
            Vector3 muzzlePos,
            Vector3 shotForward,
            WeaponDef def,
            int shooterId,
            bool isPlayerOwnShot,
            bool isSuppressedOverride)
        {
            if (IsHeadless || pool.Count == 0) return;

            Camera cam = (BattleDirector.Instance != null && BattleDirector.Instance.View != null)
                ? BattleDirector.Instance.View
                : ModCameraUtil.GetActiveCamera();
            if (cam == null) return;

            float now = Time.time;
            float distSq = (cam.transform.position - muzzlePos).sqrMagnitude;
            if (float.IsNaN(distSq) || float.IsInfinity(distSq)) return;

            bool isPistol = def != null && def.Pistol;
            bool isShotgun = def != null && def.Class == WeaponClass.Shotgun;
            bool isMarksman = def != null && def.Class == WeaponClass.Marksman;
            bool isSuppressed = isSuppressedOverride || (def != null && def.Suppressed);
            float mVel = def != null ? def.MuzzleVelocity : 780f;
            float bMass = def != null ? def.BulletMass : 0.004f;
            string wid = def != null ? def.Id : "";

            WeaponLoudnessProfile loud = TacticalAudioModel.GetWeaponLoudnessProfile(
                wid, isPistol, isShotgun, isMarksman, isSuppressed, mVel, bMass);
            float maxAudible = loud.MaxAudibleRangeM;
            if (!IsFinite(maxAudible) || maxAudible <= 0f || distSq > maxAudible * maxAudible) return;
            float dist = Mathf.Sqrt(distSq);

            // Track consecutive burst shots per shooter for smart burst-tail ducking
            float secSincePrev = 10f;
            int burstCount = 1;
            if (shooterBursts.Count > 256) shooterBursts.Clear();
            if (shooterBursts.TryGetValue(shooterId, out ShooterBurstState bs))
            {
                secSincePrev = now - bs.LastShotTime;
                burstCount = secSincePrev < 0.22f ? Math.Min(12, bs.ConsecutiveShots + 1) : 1;
            }
            shooterBursts[shooterId] = new ShooterBurstState { LastShotTime = now, ConsecutiveShots = burstCount };

            AcousticProfile env = DynamicWeatherAndAcousticsSystem.Instance != null
                ? DynamicWeatherAndAcousticsSystem.Instance.CurrentAcoustics
                : AtmosphereWeatherModel.EvaluateAcoustics(false, 0);

            // Outdoor wall slapback reflection probe (1 ray in shot direction for first shot of burst or player shot!)
            float wallDist = -1f;
            Vector3 wallEchoPos = muzzlePos;
            bool probeWall = (isPlayerOwnShot || (dist <= 65f && burstCount == 1))
                && env.Environment != AcousticEnvironment.IndoorCQB
                && env.Environment != AcousticEnvironment.Corridor;
            if (probeWall && shotForward.sqrMagnitude > 0.01f)
            {
                Vector3 fwd = shotForward.normalized;
                if (Physics.Raycast(muzzlePos + Vector3.up * 0.1f, fwd, out RaycastHit wh, 92f, WallEchoMask, QueryTriggerInteraction.Ignore))
                {
                    if (wh.distance >= 9.5f)
                    {
                        wallDist = wh.distance;
                        wallEchoPos = wh.point - fwd * 0.5f;
                    }
                }
            }

            GunshotLayerPlan plan = TacticalAudioModel.EvaluateGunshotLayers(
                dist, in loud, in env, secSincePrev, burstCount, wallDist, isPlayerOwnShot);

            bool shotOccluded = !isPlayerOwnShot && dist > 2.2f
                && Physics.Linecast(cam.transform.position, muzzlePos + Vector3.up * 0.1f, WallEchoMask, QueryTriggerInteraction.Ignore);
            float barrierWalls = shotOccluded ? 1f : 0f;
            float barrierAbsorb = (env.Environment == AcousticEnvironment.IndoorCQB || env.Environment == AcousticEnvironment.Corridor) ? 0.55f : 0.45f;
            BarrierAcousticResult barrier = TacticalAudioModel.EvaluateBarrierAttenuation(1f, barrierWalls, barrierAbsorb, env.Environment, false);
            float occGainMult = shotOccluded ? barrier.AttenuatedGain01 : 1f;
            float tailCutoff = shotOccluded ? Mathf.Min(plan.TailCutoffHz, barrier.LowPassCutoffHz) : plan.TailCutoffHz;
            float distantCutoff = shotOccluded ? Mathf.Min(plan.DistantBoomCutoffHz, barrier.LowPassCutoffHz) : plan.DistantBoomCutoffHz;
            bool isRaining = DynamicWeatherAndAcousticsSystem.Instance != null && DynamicWeatherAndAcousticsSystem.Instance.CurrentWeather == WeatherMode.Rain;
            float battleNoise01 = Mathf.Clamp01(burstCount / 10f);
            LastShotAiHearingRadiusM = TacticalAudioModel.ComputeAiHearingRadiusM(
                loud.MaxAudibleRangeM, isSuppressed, mVel < 350f, barrierWalls, env.Environment, isRaining ? 0.65f : 0.08f, battleNoise01);

            variantCounter++;

            // Layer 1: Crisp mechanical bolt carrier layer at close range (<= 14m)
            if (plan.BoltMechGain > 0.04f)
            {
                string boltKey = isPistol ? "bolt_pistol" : (isMarksman ? "bolt_sniper" : "bolt_rifle");
                AudioClip[] fallbackBolts = isPistol ? boltPistolClips : (isMarksman ? boltSniperClips : boltRifleClips);
                AudioClip boltClip = PickExternalBankClip(boltKey, variantCounter)
                    ?? (fallbackBolts != null && fallbackBolts.Length > 0 ? fallbackBolts[variantCounter % fallbackBolts.Length] : null);
                if (boltClip != null)
                {
                    float pitch = AudioRange(0.95f, 1.05f);
                    ScheduleOrPlay(now + 0.018f, boltClip, muzzlePos, plan.BoltMechGain * 0.55f, pitch, 14000f,
                        isPlayerOwnShot ? 0.25f : 1.0f, AudioBusPriority.FootstepOrFoley);
                }
            }

            // Layer 2: Environment-matched acoustic reverb/tail layer (gives Barrett/SCAR-H natural 1.5-2.5s decay!)
            if (plan.TailGain > 0.03f)
            {
                int envIdx = Mathf.Clamp((int)env.Environment, 0, tailByEnv.Length - 1);
                string envTailKey = EnvTailKey(env.Environment);
                AudioClip tailClip = PickExternalBankClip(envTailKey, variantCounter) ?? tailByEnv[envIdx];
                if (tailClip != null)
                {
                    float tailDelay = Mathf.Clamp(dist / TacticalAudioModel.SpeedOfSoundMps + env.EarlyReflectionMs * 0.0007f, 0.014f, 0.95f);
                    float tailPitch = (loud.TailPitch > 0f ? loud.TailPitch : loud.Tier >= WeaponLoudnessTier.MagnumSniper ? 0.84f
                        : (loud.Tier <= WeaponLoudnessTier.PistolOrSmg ? 1.12f : 0.98f)) * AudioRange(0.94f, 1.06f);
                    AudioBusPriority prio = dist <= 22f ? AudioBusPriority.NearShotOrPlayer
                        : (dist <= 65f ? AudioBusPriority.MidShot : AudioBusPriority.FarShotOrTail);
                    ScheduleOrPlay(now + tailDelay, tailClip, muzzlePos, plan.TailGain * 0.52f * occGainMult, tailPitch,
                        tailCutoff, dist <= 12f ? 0.72f : 0.92f, prio);
                }
            }

            // Layer 3: Outdoor wall slapback echo (real raycast distance -> 2*d / 343s delayed filtered reflection!)
            if (plan.WallEchoGain > 0.04f)
            {
                AudioClip echoClip = PickExternalBankClip("tail_urban", variantCounter) ?? tailByEnv[(int)AcousticEnvironment.SemiEnclosed];
                if (echoClip != null)
                {
                    ScheduleOrPlay(now + CombatSoundMix.EchoDelay(wallDist, (wallEchoPos - cam.transform.position).magnitude, dist),
                        echoClip, wallEchoPos, plan.WallEchoGain * 0.45f * occGainMult,
                        AudioRange(0.90f, 1.02f), plan.WallEchoCutoffHz, 0.95f, AudioBusPriority.FarShotOrTail);
                }
            }

            // Layer 4: Distant low-frequency thunderous boom (> 28m, speed-of-sound delayed!)
            if (plan.DistantBoomGain > 0.04f)
            {
                string dKey = loud.Tier >= WeaponLoudnessTier.FullPowerRifleMg ? "distant_heavy"
                    : (loud.Tier <= WeaponLoudnessTier.PistolOrSmg ? "distant_pistol" : "distant_rifle");
                AudioClip[] dFallback = loud.Tier >= WeaponLoudnessTier.FullPowerRifleMg ? distantHeavyClips
                    : (loud.Tier <= WeaponLoudnessTier.PistolOrSmg ? distantPistolClips : distantRifleClips);
                AudioClip dClip = PickExternalBankClip(dKey, variantCounter)
                    ?? (dFallback != null && dFallback.Length > 0 ? dFallback[variantCounter % dFallback.Length] : null);
                if (dClip != null)
                {
                    ScheduleOrPlay(now + plan.DistantBoomDelaySec, dClip, muzzlePos, plan.DistantBoomGain * 0.62f * occGainMult,
                        AudioRange(0.90f, 1.06f), distantCutoff, 0.95f, AudioBusPriority.FarShotOrTail);
                }
            }

            // Layer 5: Delayed floor-aware brass/steel shell casing drop (player or close shooter <= 12m!)
            if (loud.EjectsShellCasing && dist <= 12.2f && casings.Admit(now, Position(muzzlePos)))
            {
                FootstepSurfaceKind floorSurf = DynamicWeatherAndAcousticsSystem.ProbeFloorSurfaceAt(muzzlePos - Vector3.up * 0.9f);
                CasingBouncePlan casing = TacticalAudioModel.EvaluateCasingDrop(
                    floorSurf, dist, isShotgun, bMass >= 0.009f, NextAudioFloat());
                if (casing.Gain01 > 0.03f)
                {
                    AudioClip cClip = PickCasingClip(floorSurf, variantCounter);
                    if (cClip != null)
                    {
                        Vector3 side = Vector3.Cross(Vector3.up, shotForward).normalized;
                        Vector3 dropPos = muzzlePos + side * AudioRange(0.25f, 0.65f) - Vector3.up * 1.1f;
                        ScheduleOrPlay(now + casing.FirstBounceDelaySec, cClip, dropPos, casing.Gain01 * 0.58f * occGainMult,
                            casing.Pitch, casing.MetallicRing ? 15500f : 6500f, isPlayerOwnShot ? 0.55f : 0.95f, AudioBusPriority.FootstepOrFoley);
                    }
                }
            }
        }

        public void PlayMaterialImpact(Vector3 hitPos, ImpactSurfaceKind material, float impactEnergy = 1.5f)
        {
            if (IsHeadless || pool.Count == 0) return;
            float now = Time.time;
            if (impacts.Full(now)) return;

            Camera cam = (BattleDirector.Instance != null && BattleDirector.Instance.View != null)
                ? BattleDirector.Instance.View
                : ModCameraUtil.GetActiveCamera();
            if (cam == null) return;

            float maxDist = (material == ImpactSurfaceKind.Metal || material == ImpactSurfaceKind.ArmorPlate
                || material == ImpactSurfaceKind.Helmet || material == ImpactSurfaceKind.Glass) ? 48f : 36f;
            float distSq = (cam.transform.position - hitPos).sqrMagnitude;
            if (float.IsNaN(distSq) || float.IsInfinity(distSq) || distSq > maxDist * maxDist) return;
            float dist = Mathf.Sqrt(distSq);

            if (!impacts.Admit(now, Position(hitPos))) return;
            variantCounter++;

            int idx = Mathf.Clamp((int)material, 0, impactByMaterial.Length - 1);
            AudioClip clip = PickExternalBankClip(ImpactKeys[idx], variantCounter) ?? impactByMaterial[idx];
            if (clip == null) return;

            float atten = 1f / (1f + distSq * 0.018f);
            float safeEnergy = IsFinite(impactEnergy) ? impactEnergy : 1.5f;
            float eScale = Mathf.Clamp(0.68f + safeEnergy * 0.16f, 0.55f, 1.25f);
            float gain = Mathf.Min(atten * eScale * 0.63f, 0.76f);
            float cutoff = Mathf.Lerp(17000f, 2400f, Mathf.Clamp01(dist / maxDist));
            float pitch = AudioRange(0.90f, 1.12f);

            AudioBusPriority prio = dist <= 16f ? AudioBusPriority.FootstepOrFoley : AudioBusPriority.MidShot;
            PlayImmediate(clip, hitPos, gain, pitch, cutoff, 1.0f, prio);
        }

        /// <summary>
        /// Multi-layer explosion acoustics (close punch + delayed shrapnel/debris rain + speed-of-sound thunder).
        /// Strictly NO ear ringing / tinnitus / audio muffling per IDEA-004 [NO]!
        /// </summary>
        public void PlayMultiLayerExplosion(Vector3 blastPos, float blastRadiusM, bool isMortarOrHeavy)
        {
            if (IsHeadless || pool.Count == 0) return;
            float now = Time.time;

            Camera cam = (BattleDirector.Instance != null && BattleDirector.Instance.View != null)
                ? BattleDirector.Instance.View
                : ModCameraUtil.GetActiveCamera();
            if (cam == null) return;

            float distSq = (cam.transform.position - blastPos).sqrMagnitude;
            if (float.IsNaN(distSq) || float.IsInfinity(distSq)) return;
            float range = isMortarOrHeavy ? 360f : 240f;
            if (distSq > range * range || !explosions.Admit(now, Position(blastPos))) return;
            variantCounter++;
            float dist = Mathf.Sqrt(distSq);
            float safeBlastR = (IsFinite(blastRadiusM) && blastRadiusM > 0f) ? blastRadiusM : (isMortarOrHeavy ? 12f : 6f);
            ExplosionLayerPlan plan = TacticalAudioModel.EvaluateExplosionLayers(dist, safeBlastR, isMortarOrHeavy);

            if (plan.ClosePunchGain > 0.05f)
            {
                AudioClip c = PickExternalBankClip("exp_close", variantCounter) ?? expCloseClip;
                if (c != null)
                {
                    PlayImmediate(c, blastPos, plan.ClosePunchGain * 0.68f,
                        isMortarOrHeavy ? 0.86f : AudioRange(0.95f, 1.06f),
                        16000f, 0.85f, AudioBusPriority.NearBlastOrCrack);
                }
            }

            if (plan.DebrisRainGain > 0.05f)
            {
                AudioClip d = PickExternalBankClip("exp_debris", variantCounter) ?? expDebrisClip;
                if (d != null)
                {
                    ScheduleOrPlay(now + plan.DebrisDelaySec, d, blastPos, plan.DebrisRainGain * 0.56f,
                        AudioRange(0.90f, 1.10f), 9500f, 0.92f, AudioBusPriority.MidShot);
                }
            }

            if (plan.DistantRumbleGain > 0.05f)
            {
                AudioClip r = PickExternalBankClip("exp_distant", variantCounter) ?? expDistantClip;
                if (r != null)
                {
                    ScheduleOrPlay(now + plan.DistantRumbleDelaySec, r, blastPos, plan.DistantRumbleGain * 0.74f,
                        isMortarOrHeavy ? 0.82f : AudioRange(0.90f, 1.02f),
                        plan.DistantRumbleCutoffHz, 0.95f, dist <= 48f ? AudioBusPriority.NearBlastOrCrack : AudioBusPriority.MidShot);
                }
            }
        }

        public void PlayTacticalClick(Vector3 worldPos, string bankKey, float gain, float pitch, float cutoffHz, float spatialBlend, AudioClip fallbackClip)
        {
            if (IsHeadless || pool.Count == 0) return;
            variantCounter++;
            AudioClip clip = PickExternalBankClip(bankKey, variantCounter) ?? fallbackClip;
            if (clip == null) return;
            PlayImmediate(clip, worldPos, gain, pitch, cutoffHz, spatialBlend, AudioBusPriority.FootstepOrFoley);
        }

        public void ScheduleVoiceClip(float delaySec, AudioClip clip, Vector3 worldPos, float gain, float pitch, float cutoffHz, float spatialBlend, AudioBusPriority priority)
        {
            if (IsHeadless || clip == null || pool.Count == 0) return;
            ScheduleOrPlay(Time.time + Mathf.Max(0f, delaySec), clip, worldPos, gain, pitch, cutoffHz, spatialBlend, priority);
        }

        // =========================================================================
        //  VOICE POOL ALLOCATION & PRIORITY PREEMPTION
        // =========================================================================

        private void ScheduleOrPlay(float playAt, AudioClip clip, Vector3 worldPos, float gain, float pitch, float cutoffHz, float spatialBlend, AudioBusPriority priority)
        {
            if (clip == null || !IsFinite(playAt) || !IsFinite(gain) || !IsFinite(worldPos) || gain <= 0.008f) return;
            if (playAt <= Time.time + 0.012f)
            {
                PlayImmediate(clip, worldPos, gain, pitch, cutoffHz, spatialBlend, priority);
                return;
            }
            int freeSlot = -1;
            int lowestIdx = -1;
            int lowestPrio = (int)priority;
            for (int i = 0; i < pending.Length; i++)
            {
                if (!pending[i].Active) { freeSlot = i; break; }
                if ((int)pending[i].Priority < lowestPrio)
                {
                    lowestPrio = (int)pending[i].Priority;
                    lowestIdx = i;
                }
            }
            int idx = freeSlot >= 0 ? freeSlot : lowestIdx;
            if (idx < 0) return;
            pending[idx] = new ScheduledSound
            {
                Active = true,
                PlayAt = playAt,
                Clip = clip,
                WorldPos = worldPos,
                Gain = gain,
                Pitch = pitch,
                CutoffHz = cutoffHz,
                SpatialBlend = spatialBlend,
                Priority = priority
            };
        }

        private void PlayImmediate(AudioClip clip, Vector3 worldPos, float gain, float pitch, float cutoffHz, float spatialBlend, AudioBusPriority priority)
        {
            if (clip == null || !IsFinite(gain) || !IsFinite(worldPos) || gain <= 0.008f || pool.Count == 0) return;
            float safePitch = IsFinite(pitch) ? Mathf.Clamp(pitch, 0.55f, 1.55f) : 1f;
            float safeSpatial = IsFinite(spatialBlend) ? Mathf.Clamp01(spatialBlend) : 1f;
            float safeCutoff = IsFinite(cutoffHz) ? cutoffHz : 22000f;

            float activeEnergy = 0f;
            int sameOrLowerCount = 0;
            VoiceSlot free = null;
            VoiceSlot victim = null;
            float worstScore = float.MaxValue;

            for (int i = 0; i < pool.Count; i++)
            {
                VoiceSlot v = pool[i];
                if (v.Source == null) continue;
                if (!v.Source.isPlaying)
                {
                    if (free == null) free = v;
                    continue;
                }
                activeEnergy += v.BaseGain;
                if ((int)v.Priority <= (int)priority) sameOrLowerCount++;
                float sc = (int)v.Priority * 2f + v.BaseGain * 35f;
                if (sc < worstScore && (int)v.Priority <= (int)priority)
                {
                    worstScore = sc;
                    victim = v;
                }
            }

            // Never cut a playing voice just because it precedes a free slot in the pool.
            VoiceSlot chosen = free ?? victim;
            int tierCap = priority <= AudioBusPriority.FarShotOrTail ? 5
                : (priority <= AudioBusPriority.MidShot ? 9 : PoolSize);
            float busMult = TacticalAudioModel.ComputePriorityBusGainMultiplier(priority, activeEnergy + Mathf.Clamp01(gain), sameOrLowerCount, tierCap);
            busMult *= CombatSoundMix.MaskingGain(priority, foregroundUntil - Time.time);
            if (!IsFinite(busMult) || busMult <= 0.01f || chosen == null || chosen.Source == null) return;

            float fxVol = IsFinite(GameSettings.EffectsVolume) ? Mathf.Clamp01(GameSettings.EffectsVolume) : 1f;
            chosen.Source.Stop();
            chosen.Go.transform.position = worldPos;
            chosen.Source.clip = clip;
            chosen.Source.spatialBlend = safeSpatial;
            chosen.Source.pitch = safePitch;
            chosen.Source.priority = Mathf.Clamp(140 - (int)priority, 20, 128);
            chosen.Priority = priority;
            chosen.BaseGain = Mathf.Clamp01(gain);
            chosen.Source.volume = Mathf.Clamp01(chosen.BaseGain * busMult * fxVol);
            chosen.EndsAt = Time.time + clip.length / Mathf.Max(0.4f, chosen.Source.pitch);

            if (chosen.LowPass != null)
            {
                float targetCutoff = safeCutoff < 17500f ? Mathf.Clamp(safeCutoff, 350f, 22000f) : 22000f;
                if (Mathf.Abs(targetCutoff - chosen.LastCutoffHz) > 80f)
                {
                    chosen.LowPass.cutoffFrequency = targetCutoff;
                    chosen.LastCutoffHz = targetCutoff;
                }
            }

            chosen.Source.Play();
        }

        private static string EnvTailKey(AcousticEnvironment env)
        {
            switch (env)
            {
                case AcousticEnvironment.IndoorCQB: return "tail_room";
                case AcousticEnvironment.Corridor: return "tail_corridor";
                case AcousticEnvironment.Trench: return "tail_trench";
                case AcousticEnvironment.Forest: return "tail_forest";
                case AcousticEnvironment.SemiEnclosed: return "tail_urban";
                default: return "tail_open";
            }
        }

        private AudioClip PickCasingClip(FootstepSurfaceKind surf, int seed)
        {
            string key = surf == FootstepSurfaceKind.Metal ? "casing_metal"
                : (surf == FootstepSurfaceKind.Wood || surf == FootstepSurfaceKind.Linoleum ? "casing_wood"
                : (surf == FootstepSurfaceKind.Puddle ? "casing_water"
                : (surf == FootstepSurfaceKind.Earth || surf == FootstepSurfaceKind.Grass || surf == FootstepSurfaceKind.Foliage ? "casing_dirt"
                : "casing_concrete")));
            AudioClip ext = PickExternalBankClip(key, seed);
            if (ext != null) return ext;

            AudioClip[] fb = surf == FootstepSurfaceKind.Metal ? casingMetalClips
                : (surf == FootstepSurfaceKind.Wood || surf == FootstepSurfaceKind.Linoleum ? casingWoodClips
                : (surf == FootstepSurfaceKind.Puddle ? casingWaterClips
                : (surf == FootstepSurfaceKind.Earth || surf == FootstepSurfaceKind.Grass || surf == FootstepSurfaceKind.Foliage ? casingDirtClips
                : casingConcreteClips)));
            return (fb != null && fb.Length > 0) ? fb[Math.Abs(seed) % fb.Length] : null;
        }

        // =========================================================================
        //  PHYSICAL MULTI-TAP PROCEDURAL FALLBACK SYNTHESIS (COMPACT, ZERO FILES)
        // =========================================================================

        private AudioClip RegisterClip(string name, float[] samples)
        {
            AudioClip c = AudioClip.Create(name, samples.Length, 1, SampleRate, false);
            c.hideFlags = HideFlags.HideAndDontSave;
            c.SetData(samples, 0);
            ownedProceduralClips.Add(c);
            return c;
        }

        private bool HasExternalBank(string key) => externalBanks.TryGetValue(key, out List<AudioClip> list) && list.Count > 0;

        private void BuildProceduralFallbacks()
        {
            // Skip procedural synthesis for any bank already provided by real WAVs in Audio\SFX\ (zero duplicate RAM!)
            if (!HasExternalBank("tail_open"))     tailByEnv[(int)AcousticEnvironment.Outdoor]      = BuildEnvTailClip("DW_Tail_Open",     2.25f, 2.2f, 0.22f, new[] { 0.045f, 0.115f, 0.230f, 0.410f }, 101);
            if (!HasExternalBank("tail_urban"))    tailByEnv[(int)AcousticEnvironment.SemiEnclosed] = BuildEnvTailClip("DW_Tail_Urban",    1.85f, 3.1f, 0.34f, new[] { 0.028f, 0.068f, 0.132f, 0.215f, 0.340f }, 202);
            if (!HasExternalBank("tail_room"))     tailByEnv[(int)AcousticEnvironment.IndoorCQB]    = BuildEnvTailClip("DW_Tail_Room",     1.05f, 5.8f, 0.46f, new[] { 0.012f, 0.024f, 0.041f, 0.065f, 0.098f }, 303);
            if (!HasExternalBank("tail_corridor")) tailByEnv[(int)AcousticEnvironment.Corridor]     = BuildEnvTailClip("DW_Tail_Corridor", 1.25f, 4.4f, 0.50f, new[] { 0.011f, 0.022f, 0.033f, 0.046f, 0.062f, 0.088f }, 404);
            if (!HasExternalBank("tail_forest"))   tailByEnv[(int)AcousticEnvironment.Forest]       = BuildEnvTailClip("DW_Tail_Forest",   1.55f, 3.6f, 0.26f, new[] { 0.036f, 0.082f, 0.155f, 0.260f }, 505);
            if (!HasExternalBank("tail_trench"))   tailByEnv[(int)AcousticEnvironment.Trench]       = BuildEnvTailClip("DW_Tail_Trench",   1.10f, 5.2f, 0.32f, new[] { 0.014f, 0.029f, 0.058f, 0.118f }, 606);

            if (!HasExternalBank("distant_heavy"))  distantHeavyClips  = new[] { BuildDistantBoomClip("DW_FarHeavy0", 2.05f, 68f, 1.00f, 701), BuildDistantBoomClip("DW_FarHeavy1", 1.90f, 76f, 0.96f, 702) };
            if (!HasExternalBank("distant_rifle"))  distantRifleClips  = new[] { BuildDistantBoomClip("DW_FarRifle0", 1.55f, 96f, 0.85f, 711), BuildDistantBoomClip("DW_FarRifle1", 1.45f, 108f, 0.82f, 712) };
            if (!HasExternalBank("distant_pistol")) distantPistolClips = new[] { BuildDistantBoomClip("DW_FarPist0",  0.95f, 145f, 0.65f, 721) };

            if (!HasExternalBank("bolt_rifle"))  boltRifleClips  = new[] { BuildBoltClip("DW_BoltRifle0", 0.068f, 2450f, 801), BuildBoltClip("DW_BoltRifle1", 0.062f, 2720f, 802) };
            if (!HasExternalBank("bolt_pistol")) boltPistolClips = new[] { BuildBoltClip("DW_BoltPist0",  0.048f, 3150f, 811) };
            if (!HasExternalBank("bolt_sniper")) boltSniperClips = new[] { BuildBoltClip("DW_BoltSnip0",  0.085f, 1980f, 821) };

            if (!HasExternalBank("impact_concrete"))   impactByMaterial[(int)ImpactSurfaceKind.Concrete]   = BuildImpactClip("DW_ImpConcrete", 0.24f, 0.42f, 1150f, 0.00f, 901);
            if (!HasExternalBank("impact_brick"))      impactByMaterial[(int)ImpactSurfaceKind.Brick]      = BuildImpactClip("DW_ImpBrick",    0.26f, 0.46f, 920f,  0.00f, 902);
            if (!HasExternalBank("impact_wood"))       impactByMaterial[(int)ImpactSurfaceKind.Wood]       = BuildImpactClip("DW_ImpWood",     0.22f, 0.36f, 440f,  0.14f, 903);
            if (!HasExternalBank("impact_metal"))      impactByMaterial[(int)ImpactSurfaceKind.Metal]      = BuildImpactClip("DW_ImpMetal",    0.34f, 0.28f, 2650f, 0.55f, 904);
            if (!HasExternalBank("impact_dirt"))       impactByMaterial[(int)ImpactSurfaceKind.Dirt]       = BuildImpactClip("DW_ImpDirt",     0.25f, 0.20f, 220f,  0.00f, 905);
            if (!HasExternalBank("impact_water"))      impactByMaterial[(int)ImpactSurfaceKind.Water]      = BuildImpactClip("DW_ImpWater",    0.36f, 0.55f, 680f,  0.06f, 906);
            if (!HasExternalBank("impact_glass"))      impactByMaterial[(int)ImpactSurfaceKind.Glass]      = BuildImpactClip("DW_ImpGlass",    0.32f, 0.72f, 4200f, 0.45f, 907);
            if (!HasExternalBank("impact_flesh"))      impactByMaterial[(int)ImpactSurfaceKind.Flesh]      = BuildImpactClip("DW_ImpFlesh",    0.16f, 0.22f, 185f,  0.00f, 908);
            if (!HasExternalBank("impact_helmet"))     impactByMaterial[(int)ImpactSurfaceKind.Helmet]     = BuildImpactClip("DW_ImpHelmet",   0.28f, 0.34f, 1780f, 0.48f, 909);
            if (!HasExternalBank("impact_armorplate")) impactByMaterial[(int)ImpactSurfaceKind.ArmorPlate] = BuildImpactClip("DW_ImpPlate",    0.26f, 0.30f, 1340f, 0.52f, 910);

            if (!HasExternalBank("casing_metal"))    casingMetalClips    = new[] { BuildCasingClip("DW_CasMetal0", 0.48f, 5200f, 0.85f, 1001), BuildCasingClip("DW_CasMetal1", 0.44f, 5750f, 0.85f, 1002) };
            if (!HasExternalBank("casing_concrete")) casingConcreteClips = new[] { BuildCasingClip("DW_CasConc0",  0.42f, 4400f, 0.68f, 1011), BuildCasingClip("DW_CasConc1",  0.38f, 4850f, 0.68f, 1012) };
            if (!HasExternalBank("casing_wood"))     casingWoodClips     = new[] { BuildCasingClip("DW_CasWood0",  0.34f, 1950f, 0.28f, 1021) };
            if (!HasExternalBank("casing_dirt"))     casingDirtClips     = new[] { BuildCasingClip("DW_CasDirt0",  0.22f, 680f,  0.06f, 1031) };
            if (!HasExternalBank("casing_water"))    casingWaterClips    = new[] { BuildCasingClip("DW_CasWater0", 0.28f, 1420f, 0.14f, 1041) };

            if (!HasExternalBank("exp_close"))   expCloseClip   = BuildExplosionCloseClip("DW_ExpClose", 1.15f, 1101);
            if (!HasExternalBank("exp_debris"))  expDebrisClip  = BuildExplosionDebrisClip("DW_ExpDebris", 1.10f, 1102);
            if (!HasExternalBank("exp_distant")) expDistantClip = BuildDistantBoomClip("DW_ExpDistant", 2.55f, 52f, 1.0f, 1103);
        }

        private AudioClip BuildEnvTailClip(string name, float durSec, float decayRate, float brightness, float[] taps, int seed)
        {
            int len = Math.Max(1024, (int)(SampleRate * durSec));
            float[] data = new float[len];
            var rng = new SimRng(seed);
            float lp1 = 0f, lp2 = 0f;
            float peak = 0.001f;

            for (int i = 0; i < len; i++)
            {
                float t = i / (float)SampleRate;
                float n = rng.NextFloat() * 2f - 1f;
                // Progressive air absorption: tail becomes warmer/darker over time
                float coeff = SimMath.Clamp(brightness * (float)Math.Exp(-t * 1.45), 0.03f, 0.65f);
                lp1 += (n - lp1) * coeff;
                lp2 += (lp1 - lp2) * (coeff * 0.72f);

                float attack = Math.Min(1f, t / 0.018f);
                float env = attack * (float)Math.Exp(-t * decayRate);
                float tapSum = 0f;
                for (int k = 0; k < taps.Length; k++)
                {
                    float dt = t - taps[k];
                    if (dt >= 0f && dt < 0.09f)
                    {
                        tapSum += (float)Math.Exp(-dt * 42.0) * (0.55f / (1f + k * 0.35f));
                    }
                }
                float s = (lp2 * 0.80f + lp1 * 0.30f) * (env + tapSum * 0.55f);
                data[i] = s;
                float a = Math.Abs(s);
                if (a > peak) peak = a;
            }
            float norm = 0.86f / peak;
            for (int i = 0; i < len; i++) data[i] *= norm;
            return RegisterClip(name, data);
        }

        private AudioClip BuildDistantBoomClip(string name, float durSec, float bodyHz, float weight, int seed)
        {
            int len = Math.Max(1024, (int)(SampleRate * durSec));
            float[] data = new float[len];
            var rng = new SimRng(seed);
            float lp1 = 0f, lp2 = 0f;
            float peak = 0.001f;

            for (int i = 0; i < len; i++)
            {
                float t = i / (float)SampleRate;
                float n = rng.NextFloat() * 2f - 1f;
                lp1 += (n - lp1) * 0.075f;
                lp2 += (lp1 - lp2) * 0.045f;

                float f = bodyHz * (float)Math.Exp(-t * 2.2) + 34f;
                float thump = (float)Math.Sin(2.0 * Math.PI * f * t) * (float)Math.Exp(-t * 6.5) * weight;
                float roll = lp2 * (float)Math.Exp(-t * (1.8 / Math.Max(0.6f, durSec * 0.5f))) * Math.Min(1f, t / 0.025f);
                float s = thump * 0.65f + roll * 1.45f;
                data[i] = s;
                float a = Math.Abs(s);
                if (a > peak) peak = a;
            }
            float norm = 0.88f / peak;
            for (int i = 0; i < len; i++) data[i] *= norm;
            return RegisterClip(name, data);
        }

        private AudioClip BuildBoltClip(string name, float durSec, float metallicHz, int seed)
        {
            int len = Math.Max(256, (int)(SampleRate * durSec));
            float[] data = new float[len];
            var rng = new SimRng(seed);
            float peak = 0.001f;
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)SampleRate;
                float n = rng.NextFloat() * 2f - 1f;
                float snap1 = (float)Math.Exp(-t * 140.0) * (0.55f * (float)Math.Sin(2.0 * Math.PI * metallicHz * t) + 0.45f * n);
                float t2 = t - durSec * 0.42f;
                float snap2 = t2 > 0f ? (float)Math.Exp(-t2 * 160.0) * (0.60f * (float)Math.Sin(2.0 * Math.PI * (metallicHz * 1.24f) * t2) + 0.40f * n) : 0f;
                float s = snap1 + snap2 * 0.82f;
                data[i] = s;
                float a = Math.Abs(s);
                if (a > peak) peak = a;
            }
            float norm = 0.84f / peak;
            for (int i = 0; i < len; i++) data[i] *= norm;
            return RegisterClip(name, data);
        }

        private AudioClip BuildImpactClip(string name, float durSec, float bright, float ringHz, float ringMix, int seed)
        {
            int len = Math.Max(512, (int)(SampleRate * durSec));
            float[] data = new float[len];
            var rng = new SimRng(seed);
            float lp = 0f;
            float peak = 0.001f;
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)SampleRate;
                float n = rng.NextFloat() * 2f - 1f;
                lp += (n - lp) * bright;
                float crack = lp * (float)Math.Exp(-t * 36.0);
                float thud = (float)Math.Sin(2.0 * Math.PI * (120f * (float)Math.Exp(-t * 18.0) + 55f) * t) * (float)Math.Exp(-t * 24.0);
                float ring = ringMix > 0.01f
                    ? ((float)Math.Sin(2.0 * Math.PI * ringHz * t) * 0.65f + (float)Math.Sin(2.0 * Math.PI * ringHz * 1.53f * t) * 0.35f) * (float)Math.Exp(-t * 14.0) * ringMix
                    : 0f;
                float s = crack * 0.82f + thud * (0.48f - ringMix * 0.25f) + ring;
                data[i] = s;
                float a = Math.Abs(s);
                if (a > peak) peak = a;
            }
            float norm = 0.88f / peak;
            for (int i = 0; i < len; i++) data[i] *= norm;
            return RegisterClip(name, data);
        }

        private AudioClip BuildCasingClip(string name, float durSec, float ringHz, float metallic, int seed)
        {
            int len = Math.Max(512, (int)(SampleRate * durSec));
            float[] data = new float[len];
            var rng = new SimRng(seed);
            float[] bounces = { 0.0f, durSec * 0.36f, durSec * 0.64f };
            float[] bGains = { 1.0f, 0.56f, 0.28f };
            float peak = 0.001f;
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)SampleRate;
                float n = rng.NextFloat() * 2f - 1f;
                float s = 0f;
                for (int b = 0; b < bounces.Length; b++)
                {
                    float dt = t - bounces[b];
                    if (dt < 0f || dt > 0.14f) continue;
                    float f = ringHz * (1f + b * 0.04f);
                    float ting = ((float)Math.Sin(2.0 * Math.PI * f * dt) * 0.6f + (float)Math.Sin(2.0 * Math.PI * f * 1.41f * dt) * 0.4f) * (float)Math.Exp(-dt * (metallic > 0.4f ? 32.0 : 80.0));
                    float tap = n * (float)Math.Exp(-dt * 120.0);
                    s += (ting * metallic + tap * (1f - metallic * 0.5f)) * bGains[b];
                }
                data[i] = s;
                float a = Math.Abs(s);
                if (a > peak) peak = a;
            }
            float norm = 0.78f / peak;
            for (int i = 0; i < len; i++) data[i] *= norm;
            return RegisterClip(name, data);
        }

        private AudioClip BuildExplosionCloseClip(string name, float durSec, int seed)
        {
            int len = Math.Max(1024, (int)(SampleRate * durSec));
            float[] data = new float[len];
            var rng = new SimRng(seed);
            float lp = 0f;
            float peak = 0.001f;
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)SampleRate;
                float n = rng.NextFloat() * 2f - 1f;
                float coeff = SimMath.Clamp(0.45f * (float)Math.Exp(-t * 4.5), 0.04f, 0.45f);
                lp += (n - lp) * coeff;
                float shock = n * (float)Math.Exp(-t * 48.0) * 0.90f;
                float sub = (float)Math.Sin(2.0 * Math.PI * (82f * (float)Math.Exp(-t * 5.0) + 28f) * t) * (float)Math.Exp(-t * 4.2) * 0.85f;
                float body = lp * (float)Math.Exp(-t * 2.8) * 1.15f;
                float s = shock + sub + body;
                data[i] = s;
                float a = Math.Abs(s);
                if (a > peak) peak = a;
            }
            float norm = 0.92f / peak;
            for (int i = 0; i < len; i++) data[i] *= norm;
            return RegisterClip(name, data);
        }

        private AudioClip BuildExplosionDebrisClip(string name, float durSec, int seed)
        {
            int len = Math.Max(1024, (int)(SampleRate * durSec));
            float[] data = new float[len];
            var rng = new SimRng(seed);
            float[] hits = { 0.05f, 0.14f, 0.22f, 0.35f, 0.47f, 0.61f, 0.78f, 0.91f };
            float peak = 0.001f;
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)SampleRate;
                float n = rng.NextFloat() * 2f - 1f;
                float s = 0f;
                for (int k = 0; k < hits.Length; k++)
                {
                    float dt = t - hits[k];
                    if (dt < 0f || dt > 0.06f) continue;
                    s += n * (float)Math.Exp(-dt * 95.0) * (0.45f + (k % 3) * 0.20f);
                }
                data[i] = s;
                float a = Math.Abs(s);
                if (a > peak) peak = a;
            }
            float norm = 0.76f / peak;
            for (int i = 0; i < len; i++) data[i] *= norm;
            return RegisterClip(name, data);
        }
    }
}
