using System;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using UnityEngine;

namespace DummyWarMod.Audio
{
    /// <summary>
    /// Caliber-aware ballistic flyby &amp; ricochet acoustics engine (v3):
    /// - Distinct caliber banks: 5.56mm, 7.62mm, .338 Lapua, .50 BMG supersonic N-wave cracks + subsonic pistol whiz
    /// - Razor-sharp near-ear whip snap layer when bullets pass within 1.85 m of the camera!
    /// - Distinct metal vs stone ricochet zings on obstacle deflections
    /// - Automatically prefers real recorded WAVs dropped into Audio\SFX\Ballistics\ (crack_556_NN.wav, crack_762_NN.wav,
    ///   crack_338_NN.wav, crack_50bmg_NN.wav, crack_near_ear_NN.wav, whiz_pistol_NN.wav, ricochet_metal_NN.wav,
    ///   ricochet_stone_NN.wav) and falls back seamlessly to caliber-sculpted physical clips!
    /// </summary>
    public sealed class SupersonicCrackSystem : MonoBehaviour
    {
        public static SupersonicCrackSystem Instance { get; private set; }
        public float LastMachConeHalfAngleDeg { get; private set; }

        private const int VoicePoolSize = 16;
        private const int SampleRate = 22050;
        private const int ShockRate = 48000;
        private const float WhineAudibleM = 60f;
        private const float MinCrackIntervalSec = 0.048f;
        private const float MinRicochetIntervalSec = 0.070f;

        private AudioSource[] voices;
        private AudioLowPassFilter[] filters;
        private Moving[] moving;
        private readonly float[] startAt = new float[VoicePoolSize];
        private AudioClip[] shockClips; // by calibre class, three variants each
        private AudioClip[] whineClips;

        // A sound that travels with the bullet: Doppler and distance are followed every frame.
        private struct Moving
        {
            public bool Active;
            public Vector3 Position;
            public Vector3 Velocity;
            public float Gain;
            public float Pitch;
            public float Slow;
            public float Until;
        }
        private int nextVoice;

        // Caliber-keyed sculpted fallback banks
        private AudioClip[] crack556Clips;
        private AudioClip[] crack762Clips;
        private AudioClip[] crack338Clips;
        private AudioClip[] crack50BmgClips;
        private AudioClip[] nearEarSnapClips;
        private AudioClip[] whizPistolClips;
        private AudioClip[] ricochetMetalClips;
        private AudioClip[] ricochetStoneClips;

        private readonly SoundEventWindow passes = new SoundEventWindow(5, MinCrackIntervalSec, 0.42f);
        private readonly SoundEventWindow ricochets = new SoundEventWindow(3, MinRicochetIntervalSec, 0.5f);
        private float pendingFlinchPitch;
        private float pendingFlinchRoll;
        private int variantCounter;

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        private static bool IsFinite(Vector3 v) => IsFinite(v.x) && IsFinite(v.y) && IsFinite(v.z);

        private static bool IsHeadless => DummyWarMod.TestLab.TestLabConfig.IsHeadless || Application.isBatchMode;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            if (IsHeadless) return;

            try
            {
                voices = new AudioSource[VoicePoolSize];
                filters = new AudioLowPassFilter[VoicePoolSize];
                moving = new Moving[VoicePoolSize];
                for (int i = 0; i < VoicePoolSize; i++)
                {
                    var go = new GameObject($"DW_AcousticVoice_{i}");
                    go.transform.SetParent(transform, false);
                    var src = go.AddComponent<AudioSource>();
                    src.playOnAwake = false;
                    src.loop = false;
                    src.spatialBlend = 1f;
                    src.dopplerLevel = 0f;
                    // The simulation already handles range; keep Unity's positional panning only.
                    src.rolloffMode = AudioRolloffMode.Custom;
                    src.SetCustomCurve(AudioSourceCurveType.CustomRolloff, AnimationCurve.Constant(0f, 1f, 1f));
                    src.minDistance = 0.9f;
                    src.maxDistance = 38f;
                    src.priority = 55;
                    voices[i] = src;
                    filters[i] = go.AddComponent<AudioLowPassFilter>();
                    filters[i].cutoffFrequency = 22000f;
                }

                shockClips = new AudioClip[15];
                float[] waveMs = { 0.34f, 0.26f, 0.36f, 0.46f, 0.66f };
                for (int k = 0; k < 5; k++)
                    for (int v = 0; v < 3; v++)
                        shockClips[k * 3 + v] = BuildShockClip($"DW_Shock_{k}_{v}", waveMs[k] * 0.001f, 2100 + k * 31 + v * 7);
                whineClips = new[]
                {
                    BuildWhineClip("DW_Whine_0", 1.15f, 1450f, 620f, 58f, 1511),
                    BuildWhineClip("DW_Whine_1", 0.95f, 1900f, 820f, 74f, 1627),
                    BuildWhineClip("DW_Whine_2", 1.30f, 1080f, 470f, 43f, 1777)
                };

                // 5.56 / 5.45: tight sharp high-speed whip
                crack556Clips = new[]
                {
                    BuildSupersonicCrackClip("DW_Crack556_0", 0.13f, 0.0045f, 1850f, 44f, 113),
                    BuildSupersonicCrackClip("DW_Crack556_1", 0.14f, 0.0048f, 1720f, 40f, 271)
                };
                // 7.62x39 / 7.62x51 / 7.62x54R: fuller punchy rifle whip
                crack762Clips = new[]
                {
                    BuildSupersonicCrackClip("DW_Crack762_0", 0.16f, 0.0062f, 1380f, 34f, 419),
                    BuildSupersonicCrackClip("DW_Crack762_1", 0.17f, 0.0066f, 1260f, 31f, 541)
                };
                // .338 Lapua Magnum: deep heavy crack + longer pressure tail
                crack338Clips = new[]
                {
                    BuildSupersonicCrackClip("DW_Crack338_0", 0.21f, 0.0085f, 960f, 24f, 643),
                    BuildSupersonicCrackClip("DW_Crack338_1", 0.22f, 0.0090f, 890f, 22f, 733)
                };
                // .50 BMG Anti-Materiel: visceral thunder-whip sonic shockwave!
                crack50BmgClips = new[]
                {
                    BuildSupersonicCrackClip("DW_Crack50_0", 0.27f, 0.0115f, 640f, 17f, 829),
                    BuildSupersonicCrackClip("DW_Crack50_1", 0.29f, 0.0122f, 590f, 16f, 919)
                };
                // Razor-sharp near-ear snap (<= 1.85m)
                nearEarSnapClips = new[]
                {
                    BuildNearEarSnapClip("DW_NearEarSnap_0", 0.095f, 1201),
                    BuildNearEarSnapClip("DW_NearEarSnap_1", 0.105f, 1307)
                };
                // Subsonic pistol / 9x39 whiz
                whizPistolClips = new[]
                {
                    BuildSubsonicWhizClip("DW_WhizPist_0", 0.19f, 521),
                    BuildSubsonicWhizClip("DW_WhizPist_1", 0.22f, 709)
                };
                // Distinct metal vs stone ricochets
                ricochetMetalClips = new[]
                {
                    BuildRicochetClip("DW_RicoMetal_0", 0.34f, 2350f, 760f, 0.72f, 911),
                    BuildRicochetClip("DW_RicoMetal_1", 0.30f, 2680f, 890f, 0.75f, 1063)
                };
                ricochetStoneClips = new[]
                {
                    BuildRicochetClip("DW_RicoStone_0", 0.28f, 1480f, 440f, 0.42f, 1171),
                    BuildRicochetClip("DW_RicoStone_1", 0.26f, 1640f, 520f, 0.45f, 1283)
                };
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("SupersonicCrackSystem.Awake", ex);
            }
        }

        private void OnDestroy()
        {
            if (voices != null)
            {
                for (int i = 0; i < voices.Length; i++)
                {
                    if (voices[i] != null)
                    {
                        voices[i].Stop();
                        voices[i].clip = null;
                    }
                }
                voices = null;
            }
            DestroyClipArray(shockClips); shockClips = null;
            DestroyClipArray(whineClips); whineClips = null;
            DestroyClipArray(crack556Clips); crack556Clips = null;
            DestroyClipArray(crack762Clips); crack762Clips = null;
            DestroyClipArray(crack338Clips); crack338Clips = null;
            DestroyClipArray(crack50BmgClips); crack50BmgClips = null;
            DestroyClipArray(nearEarSnapClips); nearEarSnapClips = null;
            DestroyClipArray(whizPistolClips); whizPistolClips = null;
            DestroyClipArray(ricochetMetalClips); ricochetMetalClips = null;
            DestroyClipArray(ricochetStoneClips); ricochetStoneClips = null;
            if (Instance == this) Instance = null;
        }

        private static void DestroyClipArray(AudioClip[] clips)
        {
            if (clips == null) return;
            for (int i = 0; i < clips.Length; i++)
                if (clips[i] != null) Destroy(clips[i]);
        }

        /// <summary>True when this system voices bullets itself, so the game's own pass-by must stay silent.</summary>
        internal static bool OwnsFlybys => Instance != null && Instance.shockClips != null && ModConfig.EnableBallisticsOverhaul.Value;

        /// <summary>One flight step. travelledM is the distance flown before the step.</summary>
        public void ProcessBulletSegment(Vector3 a, Vector3 b, float speedMps, float massKg, float diameterM, bool tumbling, float travelledM)
        {
            if (IsHeadless || voices == null || shockClips == null || !IsFinite(speedMps) || speedMps < 90f) return;
            float now = Time.unscaledTime;
            if (passes.Full(now)) return;
            Camera cam = ModCameraUtil.GetActiveCamera();
            if (cam == null) return;
            Vector3 ear = cam.transform.position;
            if (!IsFinite(a) || !IsFinite(b) || !IsFinite(ear)) return;

            bool supersonic = speedMps > BulletAcousticModel.SpeedOfSoundMps * 1.02f;
            float reach = supersonic ? BulletAcousticModel.ShockAudibleM : 9f;
            if (ear.x < Math.Min(a.x, b.x) - reach || ear.x > Math.Max(a.x, b.x) + reach) return;
            if (ear.z < Math.Min(a.z, b.z) - reach || ear.z > Math.Max(a.z, b.z) + reach) return;

            Vector3 ab = b - a;
            float lenSq = ab.sqrMagnitude;
            if (lenSq < 1e-6f) return;
            // The closest approach belongs to exactly one step of the flight.
            float t = Vector3.Dot(ear - a, ab) / lenSq;
            if (!(t > 0f) || t > 1f) return;
            float len = Mathf.Sqrt(lenSq);
            Vector3 dir = ab / len;
            Vector3 closest = a + ab * t;
            float miss = Vector3.Distance(closest, ear);
            float flown = Mathf.Max(0f, travelledM) + len * t;
            if (miss > reach || flown < 2.5f) return;

            float fxVol = IsFinite(GameSettings.EffectsVolume) ? Mathf.Clamp01(GameSettings.EffectsVolume) : 1f;
            Vector3 velocity = dir * speedMps;
            if (supersonic && BulletAcousticModel.TryShockWave(speedMps, diameterM, miss, out BulletAcousticModel.ShockWave wave)
                && wave.LeadM <= flown) // behind the muzzle the cone never reaches the ear: only the shot is heard
            {
                Vector3 source = closest - dir * wave.LeadM;
                if (!passes.Admit(now, new SimVec3(closest.x, closest.y, closest.z))) return;
                variantCounter++;
                BulletCaliberAudioClass cal = BulletAcousticModel.ClassifyCaliber(massKg, speedMps);
                float stretch = Mathf.Clamp(Mathf.Pow(Mathf.Max(1f, miss) / 4f, 0.25f), 0.75f, 1.75f);
                float pitch = 1f / stretch * (0.97f + (variantCounter % 5) * 0.015f);
                float gain = wave.Level01 * 0.9f * fxVol;
                LastMachConeHalfAngleDeg = BulletAcousticModel.ComputeMachConeHalfAngleDeg(speedMps);
                int voice = PlayVoice(shockClips[(int)cal * 3 + variantCounter % 3], source, gain, pitch, wave.DelaySec);
                Muffle(voice, miss);
                if (miss < 10f)
                {
                    // Recorded body under the synthetic wave front, only where the ear can pick it out.
                    int body = PlayVoice(ResolveFlybyClip(BulletPassKind.SupersonicCrack, cal, variantCounter), source,
                        gain * 0.30f * (1f - miss / 10f), 1f, wave.DelaySec);
                    Muffle(body, miss);
                }
                if (tumbling && miss < 14f) PlayMoving(whineClips[variantCounter % whineClips.Length], closest, velocity, 0.5f * fxVol, 1.15f, 0.8f);

                if (miss < 1.9f)
                {
                    float jolt = (1f - miss / 1.9f) * 0.14f * Mathf.Clamp(massKg / 0.010f, 0.7f, 1.8f);
                    float side = Vector3.Dot(closest - ear, cam.transform.right) >= 0f ? -1.4f : 1.4f;
                    pendingFlinchPitch = Mathf.Clamp(pendingFlinchPitch - jolt, -0.35f, 0.35f);
                    pendingFlinchRoll = Mathf.Clamp(pendingFlinchRoll + jolt * side, -0.45f, 0.45f);
                    DummyWarMod.Tactics.CombatStaminaSystem.Instance?.NotifyCombatAdrenaline(4.5f);
                }
                return;
            }

            if (miss > 9f || !passes.Admit(now, new SimVec3(closest.x, closest.y, closest.z))) return;
            variantCounter++;
            float near = 1f - miss / 9f;
            if (tumbling)
                PlayMoving(whineClips[variantCounter % whineClips.Length], closest - dir * 4f, velocity, 0.75f * near * fxVol, 1.1f, 1.1f);
            else
                PlayMoving(ResolveFlybyClip(BulletPassKind.SubsonicWhiz, BulletCaliberAudioClass.PistolSubsonic, variantCounter),
                    closest - dir * 3f, velocity, 0.55f * near * near * fxVol, 0.95f, 0.5f);
        }

        private void Muffle(int voice, float distance)
        {
            if (voice >= 0 && filters != null && filters[voice] != null)
                filters[voice].cutoffFrequency = Mathf.Lerp(22000f, 4200f, Mathf.Clamp01(distance / BulletAcousticModel.ShockAudibleM));
        }

        private void PlayMoving(AudioClip clip, Vector3 position, Vector3 velocity, float gain, float pitch, float seconds)
        {
            int v = PlayVoice(clip, position, gain, pitch, 0f);
            if (v < 0) return;
            moving[v] = new Moving
            {
                Active = true, Position = position, Velocity = velocity, Gain = gain, Pitch = pitch,
                Slow = 0.9f, Until = Time.time + seconds
            };
            FollowVoice(v, 0f);
        }

        private void FollowVoice(int v, float dt)
        {
            Camera cam = ModCameraUtil.GetActiveCamera();
            AudioSource src = voices[v];
            if (cam == null || src == null) return;
            moving[v].Velocity *= Mathf.Exp(-moving[v].Slow * dt);
            moving[v].Position += moving[v].Velocity * dt;
            Vector3 away = moving[v].Position - cam.transform.position;
            float dist = away.magnitude;
            if (!IsFinite(dist)) { moving[v].Active = false; return; }
            float radial = dist > 0.1f ? Vector3.Dot(moving[v].Velocity, away) / dist : 0f;
            src.transform.position = moving[v].Position;
            src.pitch = Mathf.Clamp(moving[v].Pitch * BulletAcousticModel.DopplerPitch(radial), 0.3f, 2.4f);
            src.volume = Mathf.Clamp01(moving[v].Gain * 5f / (5f + dist) * Mathf.Clamp01(1.2f - dist / (WhineAudibleM * 2f)));
            Muffle(v, dist * 0.5f);
        }

        private void Update()
        {
            if (moving == null || voices == null) return;
            float dt = Time.deltaTime;
            for (int i = 0; i < moving.Length; i++)
            {
                if (startAt[i] > 0f && Time.unscaledTime >= startAt[i])
                {
                    startAt[i] = 0f;
                    if (voices[i] != null) voices[i].Play();
                }
                if (!moving[i].Active) continue;
                if (Time.time > moving[i].Until || voices[i] == null || !voices[i].isPlaying) { moving[i].Active = false; continue; }
                FollowVoice(i, dt);
            }
        }

        private AudioClip ResolveFlybyClip(BulletPassKind kind, BulletCaliberAudioClass cal, int seed)
        {
            TacticalAcousticsEngine eng = TacticalAcousticsEngine.Instance;
            if (kind == BulletPassKind.SubsonicWhiz || cal == BulletCaliberAudioClass.PistolSubsonic)
            {
                return eng?.PickExternalBankClip("whiz_pistol", seed)
                    ?? whizPistolClips[seed % whizPistolClips.Length];
            }

            string extKey;
            AudioClip[] fallback;
            switch (cal)
            {
                case BulletCaliberAudioClass.AntiMateriel50:
                    extKey = "crack_50bmg"; fallback = crack50BmgClips; break;
                case BulletCaliberAudioClass.Magnum338:
                    extKey = "crack_338"; fallback = crack338Clips; break;
                case BulletCaliberAudioClass.Rifle762:
                    extKey = "crack_762"; fallback = crack762Clips; break;
                default:
                    extKey = "crack_556"; fallback = crack556Clips; break;
            }
            return eng?.PickExternalBankClip(extKey, seed)
                ?? (fallback != null && fallback.Length > 0 ? fallback[seed % fallback.Length] : crack556Clips[0]);
        }

        /// <summary>The strike itself, then the tumbling bullet whining away along its new path.</summary>
        public void PlayRicochet(Vector3 point, Vector3 exitVelocity, float massKg, bool isMetal)
        {
            if (IsHeadless || voices == null || whineClips == null || !IsFinite(point) || !IsFinite(exitVelocity)) return;
            float now = Time.unscaledTime;
            if (ricochets.Full(now)) return;
            Camera cam = ModCameraUtil.GetActiveCamera();
            if (cam == null) return;
            float dist = Vector3.Distance(point, cam.transform.position);
            float exitSpeed = exitVelocity.magnitude;
            if (!IsFinite(dist) || dist > WhineAudibleM || exitSpeed < 60f) return;
            if (!ricochets.Admit(now, new SimVec3(point.x, point.y, point.z))) return;
            variantCounter++;

            float fxVol = IsFinite(GameSettings.EffectsVolume) ? Mathf.Clamp01(GameSettings.EffectsVolume) : 1f;
            float strike = BulletAcousticModel.EvaluateRicochetVolume(dist, exitSpeed, isMetal);
            if (strike > 0.04f)
            {
                AudioClip[] fb = isMetal ? ricochetMetalClips : ricochetStoneClips;
                AudioClip clip = TacticalAcousticsEngine.Instance?.PickExternalBankClip(isMetal ? "ricochet_metal" : "ricochet_stone", variantCounter)
                    ?? (fb != null && fb.Length > 0 ? fb[variantCounter % fb.Length] : null);
                float pitch = (isMetal ? 0.95f : 0.82f) + (variantCounter % 3) * 0.075f;
                Muffle(PlayVoice(clip, point, strike * 0.5f * fxVol, pitch, dist / BulletAcousticModel.SpeedOfSoundMps), dist);
            }
            // Heavier bullets turn over more slowly and hum lower.
            float tone = Mathf.Clamp(Mathf.Pow(0.006f / Mathf.Max(0.001f, massKg), 0.22f), 0.6f, 1.35f);
            float speedGain = Mathf.Clamp01((exitSpeed - 60f) / 260f);
            PlayMoving(whineClips[variantCounter % whineClips.Length], point, exitVelocity, (isMetal ? 1f : 0.85f) * (0.45f + 0.55f * speedGain) * fxVol, 1.35f * tone, 1.3f);
        }

        private void LateUpdate()
        {
            if (IsHeadless) return;
            if (!IsFinite(pendingFlinchPitch)) pendingFlinchPitch = 0f;
            if (!IsFinite(pendingFlinchRoll)) pendingFlinchRoll = 0f;
            if (Mathf.Abs(pendingFlinchPitch) < 0.002f && Mathf.Abs(pendingFlinchRoll) < 0.002f) return;

            Camera cam = ModCameraUtil.GetActiveCamera();
            if (cam != null)
            {
                cam.transform.localRotation = cam.transform.localRotation * Quaternion.Euler(pendingFlinchPitch, 0f, pendingFlinchRoll);
            }
            float decay = Mathf.Clamp01(ModCameraUtil.SafeClampDt(Time.unscaledDeltaTime) * 18f);
            pendingFlinchPitch = Mathf.Lerp(pendingFlinchPitch, 0f, decay);
            pendingFlinchRoll = Mathf.Lerp(pendingFlinchRoll, 0f, decay);
        }

        private int PlayVoice(AudioClip clip, Vector3 worldPos, float volume, float pitch, float delay)
        {
            if (clip == null || voices == null || !IsFinite(volume) || !IsFinite(worldPos) || volume <= 0.005f) return -1;
            int v = nextVoice;
            nextVoice = (nextVoice + 1) % voices.Length;
            AudioSource src = voices[v];
            if (src == null) return -1;

            moving[v].Active = false;
            src.Stop();
            src.transform.position = worldPos;
            src.clip = clip;
            src.volume = Mathf.Clamp01(volume);
            src.pitch = IsFinite(pitch) ? Mathf.Clamp(pitch, 0.3f, 2.4f) : 1f;
            if (filters[v] != null) filters[v].cutoffFrequency = 22000f;
            // The game's audio module ships without PlayDelayed/PlayScheduled: Update starts it on the right frame.
            startAt[v] = IsFinite(delay) && delay > 0.004f ? Time.unscaledTime + Mathf.Min(delay, 0.4f) : 0f;
            if (startAt[v] <= 0f) src.Play();
            return v;
        }

        /// <summary>N-wave front, its reflection off the ground, then sparse scattering: what a bullet crack looks like on a recording.</summary>
        private static AudioClip BuildShockClip(string name, float waveSec, int seed)
        {
            int len = (int)(ShockRate * 0.24f);
            float[] data = new float[len];
            var rng = new SimRng(seed);
            void Wave(int at, float amp, float seconds)
            {
                int n = Math.Max(6, (int)(ShockRate * seconds));
                for (int i = 0; i < n && at + i < len; i++)
                {
                    float u = i / (float)(n - 1);
                    float edge = Math.Min(1f, Math.Min(u, 1f - u) * n / 2.5f);
                    data[at + i] += (1f - 2f * u) * amp * edge;
                }
            }
            Wave(24, 1f, waveSec);
            Wave(24 + (int)(ShockRate * (0.0028f + 0.0030f * rng.NextFloat())), 0.55f, waveSec * 1.25f);
            float t = 0.008f;
            while (t < 0.20f)
            {
                float amp = 0.30f * (float)Math.Exp(-t * 26f) * (rng.NextFloat() * 1.6f - 0.8f);
                Wave((int)(t * ShockRate), amp, waveSec * (1.3f + 1.6f * rng.NextFloat()));
                t += 0.0009f + 0.0035f * rng.NextFloat();
            }
            float lp = 0f;
            for (int i = 0; i < len; i++)
            {
                float time = i / (float)ShockRate;
                lp += ((rng.NextFloat() * 2f - 1f) - lp) * 0.22f;
                float hiss = time < 0.002f ? 0f : lp * 0.16f * (float)Math.Exp(-(time - 0.002f) * 34f);
                data[i] = SimMath.Clamp((data[i] + hiss) * 0.92f, -0.98f, 0.98f);
            }
            for (int i = 0; i < 480; i++) data[len - 1 - i] *= i / 480f;
            AudioClip clip = AudioClip.Create(name, len, 1, ShockRate, false);
            clip.hideFlags = HideFlags.HideAndDontSave;
            clip.SetData(data, 0);
            return clip;
        }

        /// <summary>Hum of a bullet turning end over end: a falling tone chopped twice per turn, with torn-air noise around it.</summary>
        private static AudioClip BuildWhineClip(string name, float seconds, float fStart, float fEnd, float turnsPerSec, int seed)
        {
            int len = (int)(ShockRate * seconds);
            float[] data = new float[len];
            var rng = new SimRng(seed);
            double phase = 0.0, turn = 0.0;
            float band = 0f, low = 0f, peak = 0.001f;
            for (int i = 0; i < len; i++)
            {
                float u = i / (float)len;
                float f = fEnd + (fStart - fEnd) * (float)Math.Exp(-2.4f * u);
                phase += 2.0 * Math.PI * f / ShockRate;
                turn += 2.0 * Math.PI * turnsPerSec * (1f - 0.45f * u) / ShockRate;
                float chop = 0.62f + 0.38f * (float)Math.Sin(turn * 2.0);
                float noise = rng.NextFloat() * 2f - 1f;
                float q = 2f * (float)Math.Sin(Math.PI * f / ShockRate);
                low += q * band;
                band += q * (noise - low - 0.18f * band);
                float tone = (float)(Math.Sin(phase + 0.35 * Math.Sin(turn)) * 0.55 + Math.Sin(phase * 2.02) * 0.14);
                float env = Math.Min(1f, i / 140f) * (float)Math.Exp(-2.1f * u) * (1f - u);
                data[i] = (tone + band * 0.42f) * chop * env;
                peak = Math.Max(peak, Math.Abs(data[i]));
            }
            for (int i = 0; i < len; i++) data[i] *= 0.9f / peak;
            AudioClip clip = AudioClip.Create(name, len, 1, ShockRate, false);
            clip.hideFlags = HideFlags.HideAndDontSave;
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip BuildSupersonicCrackClip(string name, float durationSec, float nWaveSec, float snapHz, float decayRate, int seed)
        {
            int len = Math.Max(256, (int)(SampleRate * durationSec));
            float[] data = new float[len];
            var rng = new SimRng(seed);

            int nWaveSamples = Math.Max(24, (int)(SampleRate * nWaveSec));
            float lp = 0f;
            float peak = 0.001f;
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)SampleRate;
                float s = 0f;
                if (i < nWaveSamples)
                {
                    float u = i / (float)nWaveSamples;
                    // Classic N-wave ballistic shockwave signature scaled by caliber wave duration
                    s += (1f - 2f * u) * 0.96f;
                }
                float env = (float)Math.Exp(-t * decayRate);
                float noise = (rng.NextFloat() * 2f - 1f);
                lp += (noise - lp) * 0.35f;
                float snap = (float)Math.Sin(2.0 * Math.PI * (snapHz * (float)Math.Exp(-t * 14.0) + 180.0) * t) * 0.30f;
                float body = (float)Math.Sin(2.0 * Math.PI * (snapHz * 0.14f) * t) * (float)Math.Exp(-t * (decayRate * 0.65)) * 0.26f;
                s += (noise * 0.52f + lp * 0.38f + snap) * env + body;
                data[i] = s;
                float a = Math.Abs(s);
                if (a > peak) peak = a;
            }
            float norm = 0.94f / peak;
            for (int i = 0; i < len; i++) data[i] = SimMath.Clamp(data[i] * norm, -0.98f, 0.98f);

            AudioClip clip = AudioClip.Create(name, len, 1, SampleRate, false);
            clip.hideFlags = HideFlags.HideAndDontSave;
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip BuildNearEarSnapClip(string name, float durationSec, int seed)
        {
            int len = Math.Max(256, (int)(SampleRate * durationSec));
            float[] data = new float[len];
            var rng = new SimRng(seed);
            float prev = 0f;
            float peak = 0.001f;
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)SampleRate;
                float n = rng.NextFloat() * 2f - 1f;
                float hp = n - prev;
                prev = n;
                // Ultra-fast 2.2ms supersonic whip impulse right past the ear
                float whip = (float)Math.Exp(-t * 210.0) * (hp * 0.80f + (float)Math.Sin(2.0 * Math.PI * 3200f * t) * 0.45f);
                float tail = (float)Math.Exp(-t * 48.0) * n * 0.32f;
                float s = whip + tail;
                data[i] = s;
                float a = Math.Abs(s);
                if (a > peak) peak = a;
            }
            float norm = 0.92f / peak;
            for (int i = 0; i < len; i++) data[i] = SimMath.Clamp(data[i] * norm, -0.96f, 0.96f);

            AudioClip clip = AudioClip.Create(name, len, 1, SampleRate, false);
            clip.hideFlags = HideFlags.HideAndDontSave;
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip BuildSubsonicWhizClip(string name, float durationSec, int seed)
        {
            int len = Math.Max(256, (int)(SampleRate * durationSec));
            float[] data = new float[len];
            var rng = new SimRng(seed);
            float lp = 0f;

            for (int i = 0; i < len; i++)
            {
                float u = i / (float)len;
                float env = (float)Math.Sin(u * Math.PI);
                env *= env;
                // Doppler frequency drop from 640 Hz -> 230 Hz
                float freq = 640f - 410f * u;
                float tone = (float)Math.Sin(2.0 * Math.PI * freq * (i / (float)SampleRate));
                float n = rng.NextFloat() * 2f - 1f;
                lp = lp * 0.78f + n * 0.22f;
                data[i] = SimMath.Clamp((tone * 0.24f + lp * 0.65f) * env, -0.85f, 0.85f);
            }

            AudioClip clip = AudioClip.Create(name, len, 1, SampleRate, false);
            clip.hideFlags = HideFlags.HideAndDontSave;
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip BuildRicochetClip(string name, float durationSec, float fStart, float fEnd, float tonalMix, int seed)
        {
            int len = Math.Max(256, (int)(SampleRate * durationSec));
            float[] data = new float[len];
            var rng = new SimRng(seed);
            double phase = 0.0;

            for (int i = 0; i < len; i++)
            {
                float u = i / (float)len;
                float t = i / (float)SampleRate;
                float freq = fStart + (fEnd - fStart) * (float)Math.Pow(u, 0.65);
                phase += (2.0 * Math.PI * freq) / SampleRate;
                float env = (float)Math.Exp(-t * 9.5) * Math.Min(1f, u * 45f);
                float ping = (float)(Math.Sin(phase) * 0.65 + Math.Sin(phase * 2.13) * 0.22) * tonalMix;
                float grit = (rng.NextFloat() * 2f - 1f) * (float)Math.Exp(-t * 42.0) * (1.0f - tonalMix * 0.55f);
                data[i] = SimMath.Clamp((ping + grit) * env, -0.92f, 0.92f);
            }

            AudioClip clip = AudioClip.Create(name, len, 1, SampleRate, false);
            clip.hideFlags = HideFlags.HideAndDontSave;
            clip.SetData(data, 0);
            return clip;
        }
    }
}
