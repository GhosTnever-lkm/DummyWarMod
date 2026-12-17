using System;
using System.IO;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using UnityEngine;

namespace DummyWarMod.Audio
{
    /// <summary>
    /// Pure-C# RIFF/WAV reader -> Unity AudioClip (works 100% on stripped Unity 2022.3
    /// without UnityWebRequestAudioModule or external codecs!).
    /// Supports 8/16/24/32-bit PCM, 32-bit IEEE Float, and WAVE_FORMAT_EXTENSIBLE (0xFFFE),
    /// removes per-channel DC offset, and applies click-free micro-fades on boundaries.
    /// </summary>
    public static class WavLoader
    {
        private const long MaxWavFileBytes = 64L * 1024 * 1024;
        private const long MaxDecodedSamples = 32L * 1024 * 1024;

        public static AudioClip LoadFromFile(string path, string clipName = null)
        {
            return LoadFromFile(path, clipName, out _);
        }

        public static AudioClip LoadFromFile(string path, string clipName, out float rmsLinear)
        {
            return LoadFromFile(path, clipName, 1.0f, out rmsLinear);
        }

        public static AudioClip LoadFromFile(string path, string clipName, float pcmMakeupGain, out float rmsLinear)
        {
            rmsLinear = 0.14f;
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            try
            {
                long fileLen = new FileInfo(path).Length;
                if (fileLen < 44 || fileLen > MaxWavFileBytes)
                {
                    Plugin.Log?.LogWarning($"[WavLoader] Rejected WAV with invalid size ({fileLen} bytes): {path}");
                    return null;
                }

                byte[] data = File.ReadAllBytes(path);
                AudioClip clip = LoadFromBytes(data, clipName ?? Path.GetFileNameWithoutExtension(path), pcmMakeupGain, out rmsLinear);
                if (clip == null)
                {
                    Plugin.Log?.LogWarning($"[WavLoader] Rejected invalid or unsupported WAV file: {path}");
                }
                return clip;
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("WavLoader.LoadFromFile", ex);
                return null;
            }
        }

        private static bool MatchTag(byte[] b, int offset, char c0, char c1, char c2, char c3)
        {
            return b[offset] == (byte)c0
                && b[offset + 1] == (byte)c1
                && b[offset + 2] == (byte)c2
                && b[offset + 3] == (byte)c3;
        }

        public static AudioClip LoadFromBytes(byte[] bytes, string clipName)
        {
            return LoadFromBytes(bytes, clipName, out _);
        }

        public static AudioClip LoadFromBytes(byte[] bytes, string clipName, out float rmsLinear)
        {
            return LoadFromBytes(bytes, clipName, 1.0f, out rmsLinear);
        }

        public static AudioClip LoadFromBytes(byte[] bytes, string clipName, float pcmMakeupGain, out float rmsLinear)
        {
            rmsLinear = 0.14f;
            if (bytes == null || bytes.Length < 44) return null;
            if (!MatchTag(bytes, 0, 'R', 'I', 'F', 'F')) return null;
            if (!MatchTag(bytes, 8, 'W', 'A', 'V', 'E')) return null;

            bool hasFmt = false;
            int audioFormat = 0; // 1 = PCM, 3 = IEEE Float, 0xFFFE = Extensible
            int channels = 0;
            int sampleRate = 0;
            int bitsPerSample = 0;
            int dataOffset = -1;
            int dataSize = 0;

            int pos = 12;
            while (pos + 8 <= bytes.Length)
            {
                bool isFmt = MatchTag(bytes, pos, 'f', 'm', 't', ' ');
                bool isData = !isFmt && MatchTag(bytes, pos, 'd', 'a', 't', 'a');
                uint rawChunkSize = BitConverter.ToUInt32(bytes, pos + 4);
                pos += 8;

                long remaining = bytes.Length - pos;
                if (remaining < 0) break;
                int chunkSize = rawChunkSize > (uint)remaining ? (int)remaining : (int)rawChunkSize;

                if (isFmt && chunkSize >= 16)
                {
                    audioFormat = BitConverter.ToUInt16(bytes, pos);
                    channels = BitConverter.ToUInt16(bytes, pos + 2);
                    sampleRate = BitConverter.ToInt32(bytes, pos + 4);
                    bitsPerSample = BitConverter.ToUInt16(bytes, pos + 14);

                    // WAVE_FORMAT_EXTENSIBLE (0xFFFE): real subformat tag (1=PCM, 3=Float) sits at offset +24
                    if (audioFormat == 0xFFFE && chunkSize >= 40)
                    {
                        audioFormat = BitConverter.ToUInt16(bytes, pos + 24);
                    }
                    hasFmt = true;
                }
                else if (isData)
                {
                    dataOffset = pos;
                    dataSize = chunkSize;
                }

                if (hasFmt && dataOffset >= 0) break;

                long step = (long)chunkSize + (chunkSize & 1);
                if (step < 0 || pos + step > bytes.Length) break;
                pos += (int)step;
            }

            if (!hasFmt || dataOffset < 0 || dataSize <= 0 || channels < 1 || channels > 2 || sampleRate < 4000 || sampleRate > 192000)
                return null;

            bool validPcm = (audioFormat == 1) && (bitsPerSample == 8 || bitsPerSample == 16 || bitsPerSample == 24 || bitsPerSample == 32);
            bool validFloat = (audioFormat == 3) && (bitsPerSample == 32);
            if (!validPcm && !validFloat) return null;

            int bytesPerSample = bitsPerSample / 8;
            int availBytes = Math.Min(dataSize, bytes.Length - dataOffset);
            int frameBytes = bytesPerSample * channels;
            if (frameBytes <= 0) return null;
            int frames = availBytes / frameBytes;
            if (frames <= 4) return null;

            long totalSampleCount = (long)frames * channels;
            if (totalSampleCount <= 0 || totalSampleCount > MaxDecodedSamples) return null;

            float[] samples = new float[(int)totalSampleCount];
            int byteIdx = dataOffset;
            double dcSum0 = 0.0;
            double dcSum1 = 0.0;

            if (audioFormat == 1 && bitsPerSample == 8)
            {
                const float inv8 = 1f / 128f;
                for (int f = 0; f < frames; f++)
                {
                    int baseIdx = f * channels;
                    float v0 = (bytes[byteIdx++] - 128) * inv8;
                    samples[baseIdx] = v0;
                    dcSum0 += v0;
                    if (channels == 2)
                    {
                        float v1 = (bytes[byteIdx++] - 128) * inv8;
                        samples[baseIdx + 1] = v1;
                        dcSum1 += v1;
                    }
                }
            }
            else if (audioFormat == 1 && bitsPerSample == 16)
            {
                const float inv16 = 1f / 32768f;
                for (int f = 0; f < frames; f++)
                {
                    int baseIdx = f * channels;
                    short s0 = (short)(bytes[byteIdx] | (bytes[byteIdx + 1] << 8));
                    byteIdx += 2;
                    float v0 = s0 * inv16;
                    samples[baseIdx] = v0;
                    dcSum0 += v0;
                    if (channels == 2)
                    {
                        short s1 = (short)(bytes[byteIdx] | (bytes[byteIdx + 1] << 8));
                        byteIdx += 2;
                        float v1 = s1 * inv16;
                        samples[baseIdx + 1] = v1;
                        dcSum1 += v1;
                    }
                }
            }
            else if (audioFormat == 1 && bitsPerSample == 24)
            {
                const float inv24 = 1f / 8388608f;
                for (int f = 0; f < frames; f++)
                {
                    int baseIdx = f * channels;
                    int s0 = bytes[byteIdx] | (bytes[byteIdx + 1] << 8) | ((sbyte)bytes[byteIdx + 2] << 16);
                    byteIdx += 3;
                    float v0 = s0 * inv24;
                    samples[baseIdx] = v0;
                    dcSum0 += v0;
                    if (channels == 2)
                    {
                        int s1 = bytes[byteIdx] | (bytes[byteIdx + 1] << 8) | ((sbyte)bytes[byteIdx + 2] << 16);
                        byteIdx += 3;
                        float v1 = s1 * inv24;
                        samples[baseIdx + 1] = v1;
                        dcSum1 += v1;
                    }
                }
            }
            else if (audioFormat == 1 && bitsPerSample == 32)
            {
                const double inv32 = 1.0 / 2147483648.0;
                for (int f = 0; f < frames; f++)
                {
                    int baseIdx = f * channels;
                    float v0 = Mathf.Clamp((float)(BitConverter.ToInt32(bytes, byteIdx) * inv32), -1f, 1f);
                    byteIdx += 4;
                    samples[baseIdx] = v0;
                    dcSum0 += v0;
                    if (channels == 2)
                    {
                        float v1 = Mathf.Clamp((float)(BitConverter.ToInt32(bytes, byteIdx) * inv32), -1f, 1f);
                        byteIdx += 4;
                        samples[baseIdx + 1] = v1;
                        dcSum1 += v1;
                    }
                }
            }
            else
            {
                for (int f = 0; f < frames; f++)
                {
                    int baseIdx = f * channels;
                    float v0 = BitConverter.ToSingle(bytes, byteIdx);
                    byteIdx += 4;
                    if (float.IsNaN(v0) || float.IsInfinity(v0)) v0 = 0f;
                    v0 = Mathf.Clamp(v0, -1f, 1f);
                    samples[baseIdx] = v0;
                    dcSum0 += v0;
                    if (channels == 2)
                    {
                        float v1 = BitConverter.ToSingle(bytes, byteIdx);
                        byteIdx += 4;
                        if (float.IsNaN(v1) || float.IsInfinity(v1)) v1 = 0f;
                        v1 = Mathf.Clamp(v1, -1f, 1f);
                        samples[baseIdx + 1] = v1;
                        dcSum1 += v1;
                    }
                }
            }

            // Strip any residual per-channel DC offset
            float dc0 = (float)(dcSum0 / frames);
            float dc1 = channels == 2 ? (float)(dcSum1 / frames) : 0f;
            bool strip0 = Mathf.Abs(dc0) > 0.001f;
            bool strip1 = channels == 2 && Mathf.Abs(dc1) > 0.001f;
            if (strip0 || strip1)
            {
                for (int f = 0; f < frames; f++)
                {
                    int baseIdx = f * channels;
                    if (strip0) samples[baseIdx] = Mathf.Clamp(samples[baseIdx] - dc0, -1f, 1f);
                    if (strip1) samples[baseIdx + 1] = Mathf.Clamp(samples[baseIdx + 1] - dc1, -1f, 1f);
                }
            }

            // Apply ~2ms edge micro-ramp to prevent start/end pops
            int rampFrames = Math.Min(frames / 4, Math.Max(4, sampleRate / 500));
            for (int f = 0; f < rampFrames; f++)
            {
                float w = (float)f / rampFrames;
                int tailF = frames - 1 - f;
                for (int c = 0; c < channels; c++)
                {
                    samples[f * channels + c] *= w;
                    samples[tailF * channels + c] *= w;
                }
            }

            // Optional soft-limited PCM makeup gain (for under-level .50 BMG / .338 / SCAR-H WAVs to beat Clamp01 volume ceiling!)
            float safeMakeup = SimMath.Clamp(SimMath.Sanitize(pcmMakeupGain), 0.25f, 3.0f);
            if (Math.Abs(safeMakeup - 1.0f) > 0.015f)
            {
                for (int i = 0; i < samples.Length; i++)
                {
                    samples[i] = TacticalAudioModel.ApplySoftLimitedMakeup(samples[i], safeMakeup);
                }
            }

            // Measure true post-makeup whole-clip RMS directly on decoded PCM float samples (zero Unity GetData calls!)
            double sumSq = 0.0;
            for (int i = 0; i < samples.Length; i++)
            {
                double v = samples[i];
                sumSq += v * v;
            }
            rmsLinear = samples.Length > 0 ? (float)Math.Sqrt(sumSq / samples.Length) : 0.14f;

            AudioClip clip = AudioClip.Create(clipName ?? "ModAudioClip", frames, channels, sampleRate, stream: false);
            if (clip == null) return null;
            clip.SetData(samples, 0);
            return clip;
        }
    }
}
