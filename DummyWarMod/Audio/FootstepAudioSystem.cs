using System;
using System.Collections.Generic;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DummyWarMod.Audio
{
    /// <summary>
    /// Deep multi-surface Footstep, Tactical Gear Foley &amp; CQB AI Acoustic Awareness System (v3):
    /// 1. Replaces flat vanilla footsteps cleanly via Harmony Prefix on Acoustics.Footstep(at, speed, crouch, who)
    ///    while preserving full headless fallback &amp; deterministic AI acoustic detection.
    /// 2. Supports all 11 ground surfaces (Concrete, Stone, Metal, Wood, Gravel, Earth, Grass, Foliage, Puddle, Glass, Linoleum)
    ///    with 4 organic 2-phase variants (heel-strike + sole-roll + surface micro-texture) per surface — or instant
    ///    override by real recorded WAVs placed in Audio\SFX\Footsteps\step_&lt;surface&gt;_NN.wav!
    /// 3. Tracks per-walker left/right foot alternation, 5 gaits (Crouch / Walk / Sprint / WoundedLimp / Landing),
    ///    carried gear/armor weight -> nylon Cordura webbing &amp; sling rustle (0 for unarmed civilians),
    ///    outdoor rain wet-splash micro-layer, and indoor Room/Corridor early floor reflection slapback.
    /// 4. CQB AI Acoustic Footstep Hearing: loud sprinting footsteps (16..23m, dampened 0.55x through walls and masked
    ///    during active gunfire) alert nearby calm/patrolling enemies via SquadIntelModel, while stealth crouching stays
    ///    quiet (~2.5..3.5m)!
    /// </summary>
    public sealed class FootstepAudioSystem : MonoBehaviour
    {
        public static FootstepAudioSystem Instance { get; private set; }

        private const int VoicePoolSize = 8;
        private const int SampleRate = 22050;
        private const int SurfaceCount = 11;
        private const int VariantsPerSurface = 4;
        private static readonly string[] SurfaceKeys = Array.ConvertAll(
            (FootstepSurfaceKind[])Enum.GetValues(typeof(FootstepSurfaceKind)), value => "step_" + value.ToString().ToLowerInvariant());
        private const int WallOcclMask = ~((1 << 2) | (1 << 8) | (1 << 29));
        private static readonly AnimationCurve FlatOneCurve = AnimationCurve.Constant(0f, 1f, 1f);
        private uint stepRngState = 0x51A9F321u;

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        private static bool IsFinite(Vector3 v) => IsFinite(v.x) && IsFinite(v.y) && IsFinite(v.z);

        private float StepRange(float min, float max)
        {
            stepRngState = stepRngState * 1664525u + 1013904223u;
            return min + (max - min) * ((stepRngState >> 8) * (1f / 16777216f));
        }

        private sealed class StepVoice
        {
            public GameObject Go;
            public AudioSource Source;
            public AudioLowPassFilter LowPass;
            public float LastCutoffHz;
        }

        private struct WalkerState
        {
            public int StepIndex;
            public float LastStepAt;
            public float LastAiAlertAt;
            public float LastSpeed;
        }

        private readonly List<StepVoice> pool = new List<StepVoice>(VoicePoolSize);
        private readonly Dictionary<int, WalkerState> walkers = new Dictionary<int, WalkerState>(128);
        private readonly List<AudioClip> ownedClips = new List<AudioClip>(56);
        private static readonly List<CombatBrain> aiScratch = new List<CombatBrain>(24);

        private readonly AudioClip[,] surfaceClips = new AudioClip[SurfaceCount, VariantsPerSurface];
        private AudioClip[] gearRustleClips;
        private AudioClip[] rainSplashClips;

        private int nextVoice;
        private int variantCounter;
        public bool Ready { get; private set; }
        public static int AiFootstepAlertsTriggered { get; private set; }

        private static bool IsHeadless => DummyWarMod.TestLab.TestLabConfig.IsHeadless || Application.isBatchMode;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            SceneManager.sceneLoaded += OnSceneLoaded;

            if (!IsHeadless)
            {
                try
                {
                    BuildPool();
                    BuildOrganicFootstepBanks();
                    Ready = true;
                }
                catch (Exception ex)
                {
                    ModDiagnostics.LogCaught("FootstepAudioSystem.Awake", ex);
                    Ready = false;
                }
            }
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            for (int i = 0; i < ownedClips.Count; i++)
                if (ownedClips[i] != null) Destroy(ownedClips[i]);
            ownedClips.Clear();
            for (int i = 0; i < pool.Count; i++)
            {
                if (pool[i] != null && pool[i].Source != null)
                {
                    pool[i].Source.Stop();
                    pool[i].Source.clip = null;
                }
            }
            pool.Clear();
            walkers.Clear();
            aiScratch.Clear();
            Ready = false;
            if (Instance == this) Instance = null;
        }

        private void OnSceneLoaded(Scene s, LoadSceneMode mode)
        {
            walkers.Clear();
            aiScratch.Clear();
            AiFootstepAlertsTriggered = 0;
            for (int i = 0; i < pool.Count; i++)
            {
                if (pool[i].Source != null)
                {
                    if (pool[i].Source.isPlaying) pool[i].Source.Stop();
                    pool[i].Source.clip = null;
                }
            }
        }

        private void BuildPool()
        {
            for (int i = 0; i < VoicePoolSize; i++)
            {
                var go = new GameObject("DW_FootstepVoice_" + i);
                go.transform.SetParent(transform, false);
                var src = go.AddComponent<AudioSource>();
                src.playOnAwake = false;
                src.loop = false;
                src.spatialBlend = 1.0f;
                src.dopplerLevel = 0f;
                src.rolloffMode = AudioRolloffMode.Custom;
                src.SetCustomCurve(AudioSourceCurveType.CustomRolloff, FlatOneCurve);
                src.minDistance = 0.8f;
                src.maxDistance = 32f;
                src.priority = 65;

                var lp = go.AddComponent<AudioLowPassFilter>();
                lp.cutoffFrequency = 22000f;
                lp.enabled = true; // Keep FMOD DSP attached permanently (never toggle .enabled per step!)

                pool.Add(new StepVoice { Go = go, Source = src, LowPass = lp, LastCutoffHz = 22000f });
            }
        }

        // =========================================================================
        //  RUNTIME STEP HANDLER (CALLED BY HARMONY PREFIX ON Acoustics.Footstep)
        // =========================================================================

        public bool HandleFootstep(Vector3 at, float speed, float crouch, ArenaTarget who)
        {
            if (!IsFinite(at) || !IsFinite(speed) || !IsFinite(crouch)) return false;

            float now = Time.time;
            int walkerId = who != null ? who.GetInstanceID() : ((int)(at.x * 10f) * 73856093 ^ (int)(at.z * 10f) * 19349663);
            if (walkers.Count > 320) walkers.Clear();

            walkers.TryGetValue(walkerId, out WalkerState ws);
            if (ws.LastStepAt > 0f && (now - ws.LastStepAt) < 0.085f)
            {
                // Deduplicate double footstep ticks within 85ms for the same walker
                return Ready && !IsHeadless;
            }

            ws.StepIndex++;
            bool isLeft = (ws.StepIndex & 1) == 0;
            bool isLanding = ws.LastSpeed < 0.8f && speed >= 4.4f;
            ws.LastSpeed = speed;
            ws.LastStepAt = now;

            bool isPlayerSelf = who != null && who.Brain != null && who.Brain.PlayerControlled;
            bool isCivilian = who != null && who.Brain == null;
            bool isWoundedLimping = false;
            float gearWeightKg = 0f;

            if (who != null && !isCivilian)
            {
                gearWeightKg = 11.5f; // Boots, uniform, plate carrier / tactical rig & pouches
                if (who.Rifle != null && who.Rifle.Def != null)
                    gearWeightKg += Mathf.Clamp(who.Rifle.Def.Mass, 0.8f, 15.0f);
                if (who.Brain != null && TacticalCombatManager.Instance != null)
                {
                    SoldierTacticalState st = TacticalCombatManager.Instance.GetState(who.Brain);
                    if (st != null)
                    {
                        isWoundedLimping = st.LastMedical.HasLegFracture
                            || st.LastMedical.LegDamage >= 0.35f
                            || st.LastMedical.MobilityMultiplier < 0.78f;
                    }
                }
            }

            FootstepSurfaceKind surface = DynamicWeatherAndAcousticsSystem.ProbeFloorSurfaceAt(at);
            AcousticProfile env = DynamicWeatherAndAcousticsSystem.Instance != null
                ? DynamicWeatherAndAcousticsSystem.Instance.CurrentAcoustics
                : AtmosphereWeatherModel.EvaluateAcoustics(false, 0);
            bool isRaining = DynamicWeatherAndAcousticsSystem.Instance != null
                && DynamicWeatherAndAcousticsSystem.Instance.CurrentWeather == WeatherMode.Rain;

            Camera cam = (BattleDirector.Instance != null && BattleDirector.Instance.View != null)
                ? BattleDirector.Instance.View
                : ModCameraUtil.GetActiveCamera();
            float dist;
            if (cam != null)
            {
                float distSq = (cam.transform.position - at).sqrMagnitude;
                dist = (float.IsNaN(distSq) || float.IsInfinity(distSq)) ? 999f : Mathf.Sqrt(distSq);
            }
            else
            {
                dist = isPlayerSelf ? 0f : 999f;
            }

            FootstepAudioPlan plan = TacticalAudioModel.EvaluateFootstep(
                surface, speed, crouch, dist, gearWeightKg, isWoundedLimping, isLanding, isLeft, isRaining, in env, isPlayerSelf);

            // CQB AI Acoustic Footstep Hearing (runs in both live AND headless for realistic stealth & testing!)
            if (who != null && who.Brain != null && (now - ws.LastAiAlertAt) >= 0.45f)
            {
                ws.LastAiAlertAt = now;
                NotifyAiFootstepAwareness(at, who.Brain, in plan, in env, isRaining);
            }
            walkers[walkerId] = ws;

            if (IsHeadless || !Ready || pool.Count == 0)
                return false;

            if (plan.FootGain01 <= 0.012f && plan.GearRustleGain01 <= 0.012f)
                return true; // Quiet distant step: suppress vanilla too!

            // Wall occlusion muffling for footsteps behind CQB partitions
            float occlGain = 1.0f;
            float occlCutoff = plan.FootCutoffHz;
            if (!isPlayerSelf && cam != null && dist > 1.8f)
            {
                Vector3 listenerPos = cam.transform.position;
                Vector3 footEye = at + Vector3.up * 0.25f;
                if (Physics.Linecast(listenerPos, footEye, WallOcclMask, QueryTriggerInteraction.Ignore))
                {
                    BarrierAcousticResult barrier = TacticalAudioModel.EvaluateBarrierAttenuation(1f, 1f, 0.52f, env.Environment, true);
                    occlGain = barrier.AttenuatedGain01;
                    occlCutoff = Mathf.Min(occlCutoff, barrier.LowPassCutoffHz);
                }
            }

            variantCounter++;
            int vIdx = (walkerId ^ ws.StepIndex) & (VariantsPerSurface - 1);
            string extKey = SurfaceKeys[(int)surface];
            AudioClip stepClip = TacticalAcousticsEngine.Instance?.PickExternalBankClip(extKey, variantCounter)
                ?? surfaceClips[(int)surface, vIdx];

            float spatial = isPlayerSelf ? 0.35f : 1.0f;
            float fxVol = IsFinite(GameSettings.EffectsVolume) ? Mathf.Clamp01(GameSettings.EffectsVolume) : 1f;
            float jitter = StepRange(0.965f, 1.035f);
            float stepPitch = IsFinite(plan.FootPitch) ? Mathf.Clamp(plan.FootPitch * jitter, 0.72f, 1.28f) : 1f;

            // Layer 1: Primary 2-phase boot footstep
            if (stepClip != null && plan.FootGain01 > 0.012f)
            {
                float gain = plan.FootGain01 * occlGain * 0.88f * fxVol;
                if (!isPlayerSelf && dist <= 10f && gain > 0.09f)
                    TacticalAcousticsEngine.Instance?.ProtectCue();
                PlayStepImmediate(stepClip, at, gain, stepPitch, occlCutoff, spatial);
            }

            // Layer 2: Synchronized tactical gear / webbing / plate-carrier rustle (25ms offset with stride momentum!)
            if (plan.GearRustleGain01 > 0.015f)
            {
                AudioClip gearClip = TacticalAcousticsEngine.Instance?.PickExternalBankClip("gear_rustle", variantCounter)
                    ?? (gearRustleClips != null && gearRustleClips.Length > 0 ? gearRustleClips[variantCounter % gearRustleClips.Length] : null);
                if (gearClip != null)
                {
                    float gGain = plan.GearRustleGain01 * occlGain * 0.72f;
                    float gPitch = Mathf.Clamp(StepRange(0.92f, 1.08f) * (isLeft ? 0.98f : 1.02f), 0.82f, 1.18f);
                    if (TacticalAcousticsEngine.Instance != null)
                    {
                        TacticalAcousticsEngine.Instance.ScheduleVoiceClip(
                            0.025f, gearClip, at + Vector3.up * 0.95f, gGain, gPitch, Mathf.Min(occlCutoff, 9500f), spatial, AudioBusPriority.FootstepOrFoley);
                    }
                    else
                    {
                        PlayStepImmediate(gearClip, at + Vector3.up * 0.95f, gGain * fxVol, gPitch, Mathf.Min(occlCutoff, 9500f), spatial);
                    }
                }
            }

            // Layer 3: Automatic rain wetness splash layer outdoors
            if (plan.WetSplashGain01 > 0.015f)
            {
                AudioClip wetClip = TacticalAcousticsEngine.Instance?.PickExternalBankClip("step_puddle", variantCounter)
                    ?? (rainSplashClips != null && rainSplashClips.Length > 0 ? rainSplashClips[variantCounter % rainSplashClips.Length] : null);
                if (wetClip != null)
                {
                    PlayStepImmediate(wetClip, at, plan.WetSplashGain01 * occlGain * 0.62f * fxVol,
                        StepRange(0.92f, 1.12f), Mathf.Min(occlCutoff, 8800f), spatial);
                }
            }

            // Layer 4: Subtle indoor Room/Corridor early floor reflection slapback
            if (plan.IndoorReflectGain01 > 0.025f && stepClip != null && TacticalAcousticsEngine.Instance != null)
            {
                TacticalAcousticsEngine.Instance.ScheduleVoiceClip(
                    plan.IndoorReflectDelaySec, stepClip, at + Vector3.up * 0.3f,
                    plan.IndoorReflectGain01 * occlGain * 0.42f, stepPitch * 0.96f, 2800f, 0.85f, AudioBusPriority.FarShotOrTail);
            }

            return true;
        }

        private static void NotifyAiFootstepAwareness(Vector3 stepPos, CombatBrain walker, in FootstepAudioPlan plan, in AcousticProfile env, bool isRaining)
        {
            if (walker == null || !walker.Alive || plan.AiDetectRadiusM < 2.6f) return;
            TacticalCombatManager mgr = TacticalCombatManager.Instance;
            if (mgr == null || mgr.SoldierGrid == null) return;

            float queryR = plan.AiDetectRadiusM;
            if (!IsFinite(queryR) || queryR < 2.6f) return;
            aiScratch.Clear();
            try
            {
                mgr.SoldierGrid.QueryRadius(stepPos.x, stepPos.z, queryR, aiScratch);
                if (aiScratch.Count == 0) return;

                float now = Time.time;
                int walkerId = walker.GetInstanceID();
                SimVec3 stepSim = TacticalCombatManager.ToSim(stepPos);
                float queryRSq = queryR * queryR;

                for (int i = 0; i < aiScratch.Count; i++)
                {
                    CombatBrain listener = aiScratch[i];
                    if (listener == null || listener == walker || !listener.Alive || listener.PlayerControlled) continue;
                    if (listener.Team == walker.Team) continue;
                    if (listener.Captive != CombatBrain.Captivity.None) continue;
                    if (listener.EnemyVisible && listener.Enemy == walker) continue; // Already has direct visual lock

                    Vector3 listenerPos = TacticalCombatManager.SafePos(listener);
                    float distSq = (listenerPos - stepPos).sqrMagnitude;
                    if (!IsFinite(distSq) || distSq > queryRSq) continue;
                    float d = Mathf.Sqrt(distSq);

                    SoldierTacticalState lst = mgr.GetState(listener);
                    if (lst == null) continue;

                    // Apply individual soldier hearing radius skill & combat gunfire masking!
                    float skillHear = lst.Skills.HearingRadiusMult > 0.2f ? lst.Skills.HearingRadiusMult : 1.0f;
                    bool occluded = d > 2.0f && Physics.Linecast(listenerPos + Vector3.up * 1.45f, stepPos + Vector3.up * 0.45f, WallOcclMask, QueryTriggerInteraction.Ignore);
                    float effRadius = TacticalAudioModel.ComputeAiHearingRadiusM(queryR * skillHear, false, false, occluded ? 1f : 0f, env.Environment, isRaining ? 0.65f : 0.08f, Mathf.Clamp01(listener.Suppression));
                    if (!IsFinite(effRadius) || d > effRadius) continue;

                    // Feed approximate acoustic sector into both SquadIntelModel and SoldierBeliefModel (AlertLevel + BeliefState)!
                    int cueSeed = unchecked(walkerId * 31 + (int)(now * 4f));
                    lst.SquadIntel.ReceiveSquadCallout(
                        walkerId,
                        TacticalCombatManager.ToSim(listenerPos),
                        stepSim,
                        1,
                        Mathf.Clamp01(listener.Suppression + 0.15f),
                        lst.Traits.Discipline,
                        now,
                        cueSeed);
                    lst.LastSquadReport = lst.SquadIntel.CurrentReport;
                    float stepLoud01 = Mathf.Clamp01(1f - d / Mathf.Max(2.5f, effRadius));
                    lst.Belief.ObserveAcousticCue(BeliefSourceKind.Footstep, stepSim, stepLoud01, d, now, cueSeed);
                    AiFootstepAlertsTriggered++;
                }
            }
            finally
            {
                aiScratch.Clear();
            }
        }

        private void PlayStepImmediate(AudioClip clip, Vector3 worldPos, float volume, float pitch, float cutoffHz, float spatialBlend)
        {
            if (clip == null || !IsFinite(volume) || !IsFinite(worldPos) || volume <= 0.008f || pool.Count == 0) return;
            StepVoice slot = pool[nextVoice];
            nextVoice = (nextVoice + 1) % pool.Count;
            if (slot == null || slot.Source == null) return;

            slot.Source.Stop();
            slot.Go.transform.position = worldPos;
            slot.Source.clip = clip;
            slot.Source.spatialBlend = IsFinite(spatialBlend) ? Mathf.Clamp01(spatialBlend) : 1f;
            slot.Source.volume = Mathf.Clamp01(volume);
            slot.Source.pitch = IsFinite(pitch) ? Mathf.Clamp(pitch, 0.65f, 1.35f) : 1f;

            if (slot.LowPass != null)
            {
                float safeCutoff = IsFinite(cutoffHz) ? cutoffHz : 22000f;
                float targetCutoff = safeCutoff < 16500f ? Mathf.Clamp(safeCutoff, 450f, 22000f) : 22000f;
                if (Mathf.Abs(targetCutoff - slot.LastCutoffHz) > 80f)
                {
                    slot.LowPass.cutoffFrequency = targetCutoff;
                    slot.LastCutoffHz = targetCutoff;
                }
            }
            slot.Source.Play();
        }

        // =========================================================================
        //  ORGANIC 2-PHASE PHYSICAL FOOTSTEP & TACTICAL GEAR SYNTHESIS (4 VARIANTS)
        // =========================================================================

        private AudioClip RegisterClip(string name, float[] data)
        {
            // Remove DC offset and normalize cleanly with gentle anti-click edge ramps
            double dc = 0.0;
            for (int i = 0; i < data.Length; i++) dc += data[i];
            float mean = (float)(dc / data.Length);
            float peak = 0.0001f;
            for (int i = 0; i < data.Length; i++)
            {
                data[i] -= mean;
                float a = Math.Abs(data[i]);
                if (a > peak) peak = a;
            }
            float norm = 0.86f / peak;
            int rampIn = Math.Min(36, data.Length / 8);
            int rampOut = Math.Min(160, data.Length / 4);
            for (int i = 0; i < data.Length; i++)
            {
                float s = data[i] * norm;
                if (i < rampIn) s *= i / (float)rampIn;
                int rem = data.Length - 1 - i;
                if (rem < rampOut) s *= rem / (float)rampOut;
                data[i] = SimMath.Clamp(s, -0.96f, 0.96f);
            }

            AudioClip clip = AudioClip.Create(name, data.Length, 1, SampleRate, false);
            clip.hideFlags = HideFlags.HideAndDontSave;
            clip.SetData(data, 0);
            ownedClips.Add(clip);
            return clip;
        }

        private void BuildOrganicFootstepBanks()
        {
            TacticalAcousticsEngine eng = TacticalAcousticsEngine.Instance;
            for (int s = 0; s < SurfaceCount; s++)
            {
                FootstepSurfaceKind surf = (FootstepSurfaceKind)s;
                // Skip procedural synthesis if real recorded WAVs for this surface exist in Audio\SFX\Footsteps\!
                if (eng != null && eng.PickExternalBankClip("step_" + surf.ToString().ToLowerInvariant(), 0) != null)
                    continue;
                for (int v = 0; v < VariantsPerSurface; v++)
                {
                    surfaceClips[s, v] = BuildSurfaceStepVariant(surf, v, 3000 + s * 97 + v * 31);
                }
            }

            if (eng == null || eng.PickExternalBankClip("gear_rustle", 0) == null)
            {
                gearRustleClips = new AudioClip[4];
                for (int v = 0; v < 4; v++)
                    gearRustleClips[v] = BuildGearRustleClip("DW_GearRustle_" + v, 0.21f + v * 0.02f, 6100 + v * 53);
            }

            if (eng == null || eng.PickExternalBankClip("step_puddle", 0) == null)
            {
                rainSplashClips = new AudioClip[3];
                for (int v = 0; v < 3; v++)
                    rainSplashClips[v] = BuildRainSplashClip("DW_RainSplash_" + v, 0.19f + v * 0.015f, 7200 + v * 41);
            }
        }

        private AudioClip BuildSurfaceStepVariant(FootstepSurfaceKind surf, int variant, int seed)
        {
            var rng = new SimRng(seed);
            float varScale = 0.94f + variant * 0.04f; // Subtle organic pitch/body shift per variant
            float soleDelay = 0.044f + (variant % 3) * 0.008f; // Natural heel-to-sole roll cadence (44..60ms)

            float dur = surf == FootstepSurfaceKind.Puddle || surf == FootstepSurfaceKind.Gravel || surf == FootstepSurfaceKind.Foliage ? 0.25f : 0.21f;
            int len = Math.Max(1024, (int)(SampleRate * dur));
            float[] data = new float[len];

            // Pre-generate granular micro-impacts for Gravel, Glass, Foliage, Puddle
            int grainCount = surf == FootstepSurfaceKind.Gravel ? 18
                : (surf == FootstepSurfaceKind.Glass ? 12
                : (surf == FootstepSurfaceKind.Foliage ? 10
                : (surf == FootstepSurfaceKind.Puddle ? 9 : 0)));
            float[] grainTime = grainCount > 0 ? new float[grainCount] : null;
            float[] grainAmp = grainCount > 0 ? new float[grainCount] : null;
            float[] grainFreq = grainCount > 0 ? new float[grainCount] : null;
            for (int g = 0; g < grainCount; g++)
            {
                grainTime[g] = 0.012f + rng.NextFloat() * (dur * 0.68f);
                grainAmp[g] = 0.25f + rng.NextFloat() * 0.65f;
                grainFreq[g] = surf == FootstepSurfaceKind.Glass ? (2900f + rng.NextFloat() * 3400f)
                    : (surf == FootstepSurfaceKind.Puddle ? (950f + rng.NextFloat() * 2400f)
                    : (surf == FootstepSurfaceKind.Gravel ? (1200f + rng.NextFloat() * 2600f)
                    : (1600f + rng.NextFloat() * 2200f)));
            }

            float lp = 0f;
            float lp2 = 0f;
            float prevN = 0f;

            for (int i = 0; i < len; i++)
            {
                float t = i / (float)SampleRate;
                float n = rng.NextFloat() * 2f - 1f;
                float hp = n - prevN;
                prevN = n;

                // Surface-specific filter colors
                float lpCoeff = (surf == FootstepSurfaceKind.Earth || surf == FootstepSurfaceKind.Grass) ? 0.09f
                    : (surf == FootstepSurfaceKind.Wood || surf == FootstepSurfaceKind.Linoleum ? 0.14f : 0.24f);
                lp += (n - lp) * lpCoeff;
                lp2 += (lp - lp2) * (lpCoeff * 0.65f);

                // Phase 1: Boot heel strike (grounded low-mid thud, never harsh!)
                float heelHz = (surf == FootstepSurfaceKind.Metal ? 124f
                    : (surf == FootstepSurfaceKind.Wood ? 82f
                    : (surf == FootstepSurfaceKind.Concrete || surf == FootstepSurfaceKind.Stone ? 96f
                    : (surf == FootstepSurfaceKind.Earth || surf == FootstepSurfaceKind.Grass ? 62f : 88f)))) * varScale;
                float heelEnv = (float)Math.Exp(-t * (surf == FootstepSurfaceKind.Earth || surf == FootstepSurfaceKind.Grass ? 26.0 : 42.0));
                float heelFreqNow = heelHz * (float)Math.Exp(-t * 14.0) + 36f;
                float heelThump = (float)Math.Sin(2.0 * Math.PI * heelFreqNow * t) * heelEnv * 0.72f;

                // Phase 2: Sole roll & forefoot weight transfer
                float t2 = t - soleDelay;
                float soleEnv = t2 > 0f ? (float)Math.Exp(-t2 * 30.0) * Math.Min(1f, t2 / 0.012f) : 0f;
                float soleBody = soleEnv * (lp2 * 0.65f + (float)Math.Sin(2.0 * Math.PI * (heelHz * 0.78f) * Math.Max(0f, t2)) * 0.28f);

                float surfaceColor = 0f;
                switch (surf)
                {
                    case FootstepSurfaceKind.Concrete:
                        // Dry rubber scuff + tight stone slap
                        surfaceColor = lp * (float)Math.Exp(-t * 58.0) * 0.55f
                            + hp * soleEnv * 0.16f;
                        break;
                    case FootstepSurfaceKind.Stone:
                        // Crisp tile/cobble tap + light stone grit
                        surfaceColor = ((float)Math.Sin(2.0 * Math.PI * 760f * varScale * t) * 0.28f + lp * 0.55f) * (float)Math.Exp(-t * 52.0)
                            + hp * soleEnv * 0.20f;
                        break;
                    case FootstepSurfaceKind.Metal:
                        // Hollow steel catwalk/plate resonance (3 damped plate modes!)
                        float mEnv = (float)Math.Exp(-t * 18.0);
                        surfaceColor = (
                            (float)Math.Sin(2.0 * Math.PI * 335f * varScale * t) * 0.42f +
                            (float)Math.Sin(2.0 * Math.PI * 615f * varScale * t) * 0.28f +
                            (float)Math.Sin(2.0 * Math.PI * 1190f * varScale * t) * 0.16f) * mEnv
                            + hp * (float)Math.Exp(-t * 68.0) * 0.18f;
                        break;
                    case FootstepSurfaceKind.Wood:
                        // Warm wooden plank cavity resonance + subtle timber creak on sole roll
                        float wEnv = (float)Math.Exp(-t * 24.0);
                        float creak = t2 > 0.01f ? (float)Math.Sin(2.0 * Math.PI * (245f + t2 * 140f) * t2) * (float)Math.Exp(-t2 * 26.0) * 0.14f : 0f;
                        surfaceColor = ((float)Math.Sin(2.0 * Math.PI * 188f * varScale * t) * 0.48f + lp2 * 0.50f) * wEnv + creak;
                        break;
                    case FootstepSurfaceKind.Earth:
                        // Soft damped soil compression
                        surfaceColor = lp2 * (float)Math.Exp(-t * 22.0) * 0.85f + lp * soleEnv * 0.40f;
                        break;
                    case FootstepSurfaceKind.Grass:
                        // Cushioned low step + soft airy grass swish
                        float swishEnv = (float)Math.Sin(Math.Min(1f, t / dur) * Math.PI);
                        surfaceColor = lp2 * heelEnv * 0.45f + (lp - lp2) * swishEnv * 0.62f;
                        heelThump *= 0.62f;
                        break;
                    case FootstepSurfaceKind.Linoleum:
                        // Muted rubber sole tap + brief low-level rubber rub
                        surfaceColor = lp * (float)Math.Exp(-t * 65.0) * 0.45f
                            + (float)Math.Sin(2.0 * Math.PI * 920f * varScale * t) * soleEnv * 0.10f;
                        break;
                    default:
                        // Granular textures (Gravel, Glass, Foliage, Puddle)
                        float grainSum = 0f;
                        if (grainCount > 0)
                        {
                            for (int g = 0; g < grainCount; g++)
                            {
                                float dt = t - grainTime[g];
                                if (dt >= 0f && dt < 0.032f)
                                {
                                    float gDec = surf == FootstepSurfaceKind.Puddle ? 95f : (surf == FootstepSurfaceKind.Glass ? 185f : 145f);
                                    float ge = (float)Math.Exp(-dt * gDec) * grainAmp[g];
                                    float gWave = surf == FootstepSurfaceKind.Glass
                                        ? ((float)Math.Sin(2.0 * Math.PI * grainFreq[g] * dt) * 0.72f + hp * 0.28f)
                                        : ((float)Math.Sin(2.0 * Math.PI * grainFreq[g] * dt) * 0.35f + (lp - lp2) * 0.65f);
                                    grainSum += gWave * ge;
                                }
                            }
                        }
                        if (surf == FootstepSurfaceKind.Puddle)
                        {
                            float splash = (lp - lp2) * (float)Math.Exp(-t * 14.0) * Math.Min(1f, t / 0.015f) * 0.85f;
                            surfaceColor = splash + grainSum * 0.36f;
                        }
                        else if (surf == FootstepSurfaceKind.Foliage)
                        {
                            heelThump *= 0.68f;
                            surfaceColor = (lp - lp2) * (float)Math.Exp(-t * 16.0) * 0.45f + grainSum * 0.34f;
                        }
                        else
                        {
                            surfaceColor = grainSum * 0.38f + lp * (float)Math.Exp(-t * 36.0) * 0.35f;
                        }
                        break;
                }

                data[i] = heelThump + soleBody + surfaceColor;
            }

            return RegisterClip($"DW_Step_{surf}_{variant}", data);
        }

        private AudioClip BuildGearRustleClip(string name, float durSec, int seed)
        {
            int len = Math.Max(1024, (int)(SampleRate * durSec));
            float[] data = new float[len];
            var rng = new SimRng(seed);
            float lp1 = 0f, lp2 = 0f;
            float clinkAt = durSec * (0.34f + rng.NextFloat() * 0.22f);

            for (int i = 0; i < len; i++)
            {
                float t = i / (float)SampleRate;
                float u = t / durSec;
                float n = rng.NextFloat() * 2f - 1f;
                // Band-shaped Cordura fabric swish (soft mid-high without hiss!)
                lp1 += (n - lp1) * 0.32f;
                lp2 += (lp1 - lp2) * 0.09f;
                float band = lp1 - lp2;

                float env = (float)Math.Sin(u * Math.PI);
                env = env * env;
                float cloth = band * env * 0.85f;

                // Subtle damped rifle-sling / buckle metallic micro-tick
                float dt = t - clinkAt;
                float buckle = (dt >= 0f && dt < 0.035f)
                    ? ((float)Math.Sin(2.0 * Math.PI * 2650f * dt) * 0.55f + (float)Math.Sin(2.0 * Math.PI * 4120f * dt) * 0.30f)
                      * (float)Math.Exp(-dt * 125.0) * 0.22f
                    : 0f;

                data[i] = cloth + buckle;
            }
            return RegisterClip(name, data);
        }

        private AudioClip BuildRainSplashClip(string name, float durSec, int seed)
        {
            int len = Math.Max(1024, (int)(SampleRate * durSec));
            float[] data = new float[len];
            var rng = new SimRng(seed);
            float lp1 = 0f, lp2 = 0f;

            for (int i = 0; i < len; i++)
            {
                float t = i / (float)SampleRate;
                float n = rng.NextFloat() * 2f - 1f;
                lp1 += (n - lp1) * 0.42f;
                lp2 += (lp1 - lp2) * 0.14f;
                float band = lp1 - lp2;
                float env = Math.Min(1f, t / 0.012f) * (float)Math.Exp(-t * 17.5);
                data[i] = band * env;
            }
            return RegisterClip(name, data);
        }

        // =========================================================================
        //  HARMONY HOOK ON VANILLA Acoustics.Footstep
        // =========================================================================

        [HarmonyPatch(typeof(Acoustics), nameof(Acoustics.Footstep),
            new[] { typeof(Vector3), typeof(float), typeof(float), typeof(ArenaTarget) })]
        private static class Patch_Acoustics_Footstep
        {
            private static bool Prefix(Vector3 at, float speed, float crouch, ArenaTarget who)
            {
                FootstepAudioSystem sys = Instance;
                if (sys != null)
                {
                    bool replaced = sys.HandleFootstep(at, speed, crouch, who);
                    return !replaced;
                }
                return true;
            }
        }
    }
}
