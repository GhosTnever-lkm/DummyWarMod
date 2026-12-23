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

        private const int VoicePoolSize = 8;
        private const int SampleRate = 22050;
        private const float MinCrackIntervalSec = 0.048f;
        private const float MinRicochetIntervalSec = 0.070f;

        private AudioSource[] voices;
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

        private readonly SoundEventWindow passes = new SoundEventWindow(2, MinCrackIntervalSec, 0.42f);
        private readonly SoundEventWindow ricochets = new SoundEventWindow(2, MinRicochetIntervalSec, 0.5f);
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
                }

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

        public void ProcessBulletSegment(Vector3 a, Vector3 b, float speedMps, float massKg)
        {
            ProcessBulletSegment(a, b, speedMps, massKg, isSuppressedAmmo: false);
        }

        public void ProcessBulletSegment(Vector3 a, Vector3 b, float speedMps, float massKg, bool isSuppressedAmmo)
        {
            if (IsHeadless || voices == null || crack556Clips == null) return;
            float now = Time.unscaledTime;
            if (passes.Full(now)) return;

            Camera cam = ModCameraUtil.GetActiveCamera();
            if (cam == null) return;

            Vector3 lp = cam.transform.position;
            Vector3 lr = cam.transform.right;
            if (!IsFinite(a) || !IsFinite(b) || !IsFinite(lp) || !IsFinite(lr)) return;

            // Fast bounding-box pre-reject before full math
            float maxR = BulletAcousticModel.MaxCrackRadiusM + 0.5f;
            float minX = Math.Min(a.x, b.x) - maxR;
            float maxX = Math.Max(a.x, b.x) + maxR;
            if (lp.x < minX || lp.x > maxX) return;
            float minZ = Math.Min(a.z, b.z) - maxR;
            float maxZ = Math.Max(a.z, b.z) + maxR;
            if (lp.z < minZ || lp.z > maxZ) return;

            float safeSpeed = IsFinite(speedMps) ? speedMps : 0f;
            float safeMass = (IsFinite(massKg) && massKg > 0f) ? massKg : 0.004f;
            bool effectiveSuppressed = isSuppressedAmmo || safeSpeed < BulletAcousticModel.SpeedOfSoundMps;
            var res = BulletAcousticModel.EvaluateFlybyWithSuppression(
                new SimVec3(a.x, a.y, a.z),
                new SimVec3(b.x, b.y, b.z),
                new SimVec3(lp.x, lp.y, lp.z),
                new SimVec3(lr.x, lr.y, lr.z),
                safeSpeed,
                safeMass,
                effectiveSuppressed,
                out float machConeHalfAngleDeg);

            if (res.Kind == BulletPassKind.None || !passes.Admit(now, res.ClosestPoint)) return;
            LastMachConeHalfAngleDeg = IsFinite(machConeHalfAngleDeg) ? machConeHalfAngleDeg : 0f;

            variantCounter++;

            AudioClip clip = ResolveFlybyClip(res.Kind, res.CaliberClass, variantCounter);
            Vector3 soundPos = new Vector3(res.ClosestPoint.X, res.ClosestPoint.Y, res.ClosestPoint.Z);
            float fxVol = IsFinite(GameSettings.EffectsVolume) ? Mathf.Clamp01(GameSettings.EffectsVolume) : 1f;
            float calGain = res.CaliberClass == BulletCaliberAudioClass.AntiMateriel50 ? 0.96f
                : (res.CaliberClass == BulletCaliberAudioClass.Magnum338 ? 0.90f : 0.80f);
            float resVol = IsFinite(res.Volume01) ? res.Volume01 : 0f;
            float resPitch = IsFinite(res.Pitch) ? res.Pitch : 1f;
            float crack = CombatSoundMix.FlybyGain(resVol, calGain, res.IsNearEarSnap, out float snapGain);
            PlayVoice(clip, soundPos, crack * fxVol, resPitch);

            // Razor-sharp near-ear snap layer when a supersonic bullet whips right past your head (<= 1.85m)!
            if (res.IsNearEarSnap)
            {
                AudioClip snap = TacticalAcousticsEngine.Instance?.PickExternalBankClip("crack_near_ear", variantCounter)
                    ?? (nearEarSnapClips != null && nearEarSnapClips.Length > 0 ? nearEarSnapClips[variantCounter % nearEarSnapClips.Length] : null);
                if (snap != null)
                {
                    PlayVoice(snap, soundPos, snapGain * fxVol, 0.96f + (variantCounter % 4) * 0.03f);
                }
            }

            if (IsFinite(res.CameraFlinchDeg) && res.CameraFlinchDeg > 0.01f)
            {
                float safePan = IsFinite(res.StereoPan) ? res.StereoPan : 0f;
                pendingFlinchPitch = Mathf.Clamp(pendingFlinchPitch - res.CameraFlinchDeg, -0.35f, 0.35f);
                pendingFlinchRoll = Mathf.Clamp(pendingFlinchRoll + (safePan >= 0f ? -res.CameraFlinchDeg * 1.4f : res.CameraFlinchDeg * 1.4f), -0.45f, 0.45f);
                DummyWarMod.Tactics.CombatStaminaSystem.Instance?.NotifyCombatAdrenaline(4.5f);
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

        public void PlayRicochet(Vector3 point, float exitSpeedMps, bool isMetal)
        {
            if (IsHeadless || voices == null || ricochetMetalClips == null) return;
            float now = Time.unscaledTime;
            if (ricochets.Full(now)) return;

            Camera cam = ModCameraUtil.GetActiveCamera();
            if (cam == null) return;

            Vector3 delta = point - cam.transform.position;
            float distSq = delta.sqrMagnitude;
            if (!IsFinite(distSq) || distSq > 32f * 32f || !IsFinite(exitSpeedMps) || exitSpeedMps < 60f) return;
            float dist = Mathf.Sqrt(distSq);
            float vol = BulletAcousticModel.EvaluateRicochetVolume(dist, exitSpeedMps, isMetal);
            if (!IsFinite(vol) || vol <= 0.04f) return;

            if (!ricochets.Admit(now, new SimVec3(point.x, point.y, point.z))) return;
            variantCounter++;

            string extKey = isMetal ? "ricochet_metal" : "ricochet_stone";
            AudioClip[] fb = isMetal ? ricochetMetalClips : ricochetStoneClips;
            AudioClip clip = TacticalAcousticsEngine.Instance?.PickExternalBankClip(extKey, variantCounter)
                ?? (fb != null && fb.Length > 0 ? fb[variantCounter % fb.Length] : null);
            if (clip == null) return;

            float fxVol = IsFinite(GameSettings.EffectsVolume) ? Mathf.Clamp01(GameSettings.EffectsVolume) : 1f;
            float pitch = isMetal ? (0.95f + (variantCounter % 3) * 0.08f) : (0.82f + (variantCounter % 3) * 0.07f);
            PlayVoice(clip, point, vol * 0.65f * fxVol, pitch);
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

        private void PlayVoice(AudioClip clip, Vector3 worldPos, float volume, float pitch)
        {
            if (clip == null || voices == null || !IsFinite(volume) || !IsFinite(worldPos) || volume <= 0.005f) return;
            AudioSource src = voices[nextVoice];
            nextVoice = (nextVoice + 1) % voices.Length;
            if (src == null) return;

            src.Stop();
            src.transform.position = worldPos;
            src.clip = clip;
            src.volume = Mathf.Clamp01(volume);
            src.pitch = IsFinite(pitch) ? Mathf.Clamp(pitch, 0.5f, 1.8f) : 1f;
            src.Play();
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
