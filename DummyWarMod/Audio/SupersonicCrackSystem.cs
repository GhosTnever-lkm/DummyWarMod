using System;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using UnityEngine;

namespace DummyWarMod.Audio
{
    /// <summary>
    /// Procedural zero-GC ballistic acoustics engine:
    /// - Supersonic N-wave shock cracks when bullets (&gt;340 m/s) pass within 5.6 m of the player's camera
    /// - Distinct subsonic whiz (&lt;340 m/s, e.g. pistols / Subsonic ammo) within 3.4 m
    /// - Metallic/stone ricochet zings on obstacle deflections
    /// Synthesizes tiny PCM AudioClips once at startup (~45 KB total RAM, 0 external files, 6-voice pool).
    /// </summary>
    public sealed class SupersonicCrackSystem : MonoBehaviour
    {
        public static SupersonicCrackSystem Instance { get; private set; }

        private const int VoicePoolSize = 6;
        private const int SampleRate = 22050;
        private const float MinCrackIntervalSec = 0.055f;
        private const float MinRicochetIntervalSec = 0.075f;

        private AudioSource[] voices;
        private int nextVoice;
        private AudioClip[] crackClips;
        private AudioClip[] whizClips;
        private AudioClip[] ricochetClips;

        private float lastCrackAt;
        private float lastRicochetAt;
        private float pendingFlinchPitch;
        private float pendingFlinchRoll;
        private int variantCounter;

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
                    src.minDistance = 0.9f;
                    src.maxDistance = 36f;
                    voices[i] = src;
                }

                crackClips = new[]
                {
                    BuildSupersonicCrackClip(0.14f, 113),
                    BuildSupersonicCrackClip(0.16f, 271),
                    BuildSupersonicCrackClip(0.13f, 419)
                };
                whizClips = new[]
                {
                    BuildSubsonicWhizClip(0.19f, 521),
                    BuildSubsonicWhizClip(0.22f, 709)
                };
                ricochetClips = new[]
                {
                    BuildRicochetClip(0.32f, 1850f, 680f, 911),
                    BuildRicochetClip(0.28f, 2350f, 820f, 1063)
                };
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("SupersonicCrackSystem.Awake", ex);
            }
        }

        private void OnDestroy()
        {
            DestroyClipArray(crackClips);
            DestroyClipArray(whizClips);
            DestroyClipArray(ricochetClips);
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
            if (IsHeadless || voices == null || crackClips == null) return;
            float now = Time.unscaledTime;
            if (now - lastCrackAt < MinCrackIntervalSec) return;

            Camera cam = ModCameraUtil.GetActiveCamera();
            if (cam == null) return;

            Vector3 lp = cam.transform.position;
            Vector3 lr = cam.transform.right;

            // Fast bounding-box pre-reject before full math
            float maxR = BulletAcousticModel.MaxCrackRadiusM + 0.5f;
            float minX = Math.Min(a.x, b.x) - maxR;
            float maxX = Math.Max(a.x, b.x) + maxR;
            if (lp.x < minX || lp.x > maxX) return;
            float minZ = Math.Min(a.z, b.z) - maxR;
            float maxZ = Math.Max(a.z, b.z) + maxR;
            if (lp.z < minZ || lp.z > maxZ) return;

            var res = BulletAcousticModel.EvaluateFlyby(
                new SimVec3(a.x, a.y, a.z),
                new SimVec3(b.x, b.y, b.z),
                new SimVec3(lp.x, lp.y, lp.z),
                new SimVec3(lr.x, lr.y, lr.z),
                speedMps,
                massKg);

            if (res.Kind == BulletPassKind.None) return;

            lastCrackAt = now;
            variantCounter++;
            AudioClip clip = res.Kind == BulletPassKind.SupersonicCrack
                ? crackClips[variantCounter % crackClips.Length]
                : whizClips[variantCounter % whizClips.Length];

            Vector3 soundPos = new Vector3(res.ClosestPoint.X, res.ClosestPoint.Y, res.ClosestPoint.Z);
            PlayVoice(clip, soundPos, res.Volume01 * 0.78f, res.Pitch);

            if (res.CameraFlinchDeg > 0.01f)
            {
                pendingFlinchPitch = Mathf.Clamp(pendingFlinchPitch - res.CameraFlinchDeg, -0.35f, 0.35f);
                pendingFlinchRoll = Mathf.Clamp(pendingFlinchRoll + (res.StereoPan >= 0f ? -res.CameraFlinchDeg * 1.4f : res.CameraFlinchDeg * 1.4f), -0.45f, 0.45f);
                DummyWarMod.Tactics.CombatStaminaSystem.Instance?.NotifyCombatAdrenaline(4.5f);
            }
        }

        public void PlayRicochet(Vector3 point, float exitSpeedMps, bool isMetal)
        {
            if (IsHeadless || voices == null || ricochetClips == null) return;
            float now = Time.unscaledTime;
            if (now - lastRicochetAt < MinRicochetIntervalSec) return;

            Camera cam = ModCameraUtil.GetActiveCamera();
            if (cam == null) return;

            Vector3 delta = point - cam.transform.position;
            float dist = delta.magnitude;
            float vol = BulletAcousticModel.EvaluateRicochetVolume(dist, exitSpeedMps, isMetal);
            if (vol <= 0.04f) return;

            lastRicochetAt = now;
            variantCounter++;
            float pitch = isMetal ? (0.95f + (variantCounter % 3) * 0.09f) : (0.78f + (variantCounter % 3) * 0.07f);
            PlayVoice(ricochetClips[variantCounter % ricochetClips.Length], point, vol * 0.62f, pitch);
        }

        private void LateUpdate()
        {
            if (IsHeadless) return;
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
            if (clip == null || voices == null) return;
            AudioSource src = voices[nextVoice];
            nextVoice = (nextVoice + 1) % voices.Length;
            if (src == null) return;

            src.Stop();
            src.transform.position = worldPos;
            src.clip = clip;
            src.volume = Mathf.Clamp01(volume);
            src.pitch = Mathf.Clamp(pitch, 0.5f, 1.8f);
            src.Play();
        }

        private static AudioClip BuildSupersonicCrackClip(float durationSec, int seed)
        {
            int len = Math.Max(256, (int)(SampleRate * durationSec));
            float[] data = new float[len];
            var rng = new SimRng(seed);

            // Sharp N-wave pressure spike in first 6 ms + high-energy broadband snap + fast tail decay
            int nWaveSamples = (int)(SampleRate * 0.006f);
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)SampleRate;
                float s = 0f;
                if (i < nWaveSamples)
                {
                    float u = i / (float)nWaveSamples;
                    // Classic N-wave ballistic shock signature
                    s += (1f - 2f * u) * 0.95f;
                }
                float env = (float)Math.Exp(-t * 36.0);
                float noise = (rng.NextFloat() * 2f - 1f);
                float snap = (float)Math.Sin(2.0 * Math.PI * (1450.0 - t * 3800.0) * t) * 0.25f;
                s += (noise * 0.72f + snap) * env;
                data[i] = SimMath.Clamp(s, -0.98f, 0.98f);
            }

            AudioClip clip = AudioClip.Create($"DW_Crack_{seed}", len, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip BuildSubsonicWhizClip(float durationSec, int seed)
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
                // Doppler frequency drop from 620 Hz -> 240 Hz
                float freq = 620f - 380f * u;
                float tone = (float)Math.Sin(2.0 * Math.PI * freq * (i / (float)SampleRate));
                float n = rng.NextFloat() * 2f - 1f;
                lp = lp * 0.78f + n * 0.22f;
                data[i] = SimMath.Clamp((tone * 0.24f + lp * 0.65f) * env, -0.85f, 0.85f);
            }

            AudioClip clip = AudioClip.Create($"DW_Whiz_{seed}", len, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip BuildRicochetClip(float durationSec, float fStart, float fEnd, int seed)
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
                float ping = (float)(Math.Sin(phase) * 0.65 + Math.Sin(phase * 2.13) * 0.22);
                float grit = (rng.NextFloat() * 2f - 1f) * (float)Math.Exp(-t * 45.0) * 0.35f;
                data[i] = SimMath.Clamp((ping + grit) * env, -0.92f, 0.92f);
            }

            AudioClip clip = AudioClip.Create($"DW_Ricochet_{seed}", len, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
