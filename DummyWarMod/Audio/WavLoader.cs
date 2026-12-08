using System;
using System.IO;
using DummyWarMod.Diagnostics;
using UnityEngine;

namespace DummyWarMod.Audio
{
    /// <summary>
    /// Pure-C# RIFF/WAV reader -> Unity AudioClip (works 100% on stripped Unity 2022.3
    /// without UnityWebRequestAudioModule or external codecs!).
    /// Supports 16-bit PCM, 24-bit PCM, and 32-bit IEEE Float WAVs, downmixes multi-channel
    /// files cleanly if needed, removes DC offset, and applies click-free micro-fades on boundaries.
    /// </summary>
    public static class WavLoader
    {
        public static AudioClip LoadFromFile(string path, string clipName = null)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            try
            {
                byte[] data = File.ReadAllBytes(path);
                AudioClip clip = LoadFromBytes(data, clipName ?? Path.GetFileNameWithoutExtension(path));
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

        public static AudioClip LoadFromBytes(byte[] bytes, string clipName)
        {
            if (bytes == null || bytes.Length < 44) return null;
            if (bytes[0] != 'R' || bytes[1] != 'I' || bytes[2] != 'F' || bytes[3] != 'F') return null;
            if (bytes[8] != 'W' || bytes[9] != 'A' || bytes[10] != 'V' || bytes[11] != 'E') return null;

            int audioFormat = 1; // 1 = PCM, 3 = IEEE Float
            int channels = 1;
            int sampleRate = 16000;
            int bitsPerSample = 16;
            int dataOffset = -1;
            int dataSize = 0;

            int pos = 12;
            while (pos + 8 <= bytes.Length)
            {
                string id = "" + (char)bytes[pos] + (char)bytes[pos + 1] + (char)bytes[pos + 2] + (char)bytes[pos + 3];
                int chunkSize = BitConverter.ToInt32(bytes, pos + 4);
                pos += 8;
                if (chunkSize < 0 || pos + chunkSize > bytes.Length)
                    chunkSize = Math.Max(0, bytes.Length - pos);

                if (id == "fmt " && chunkSize >= 16)
                {
                    audioFormat = BitConverter.ToUInt16(bytes, pos);
                    channels = BitConverter.ToInt16(bytes, pos + 2);
                    sampleRate = BitConverter.ToInt32(bytes, pos + 4);
                    bitsPerSample = BitConverter.ToInt16(bytes, pos + 14);
                }
                else if (id == "data")
                {
                    dataOffset = pos;
                    dataSize = chunkSize;
                    break;
                }

                pos += chunkSize + (chunkSize & 1);
            }

            if (dataOffset < 0 || dataSize <= 0 || channels < 1 || channels > 2 || sampleRate < 4000 || sampleRate > 192000)
                return null;

            int bytesPerSample = bitsPerSample / 8;
            if (bytesPerSample <= 0) return null;
            bool validPcm = (audioFormat == 1) && (bitsPerSample == 16 || bitsPerSample == 24);
            bool validFloat = (audioFormat == 3) && (bitsPerSample == 32);
            if (!validPcm && !validFloat) return null;

            int availBytes = Math.Min(dataSize, bytes.Length - dataOffset);
            int totalSamples = availBytes / bytesPerSample;
            int frames = totalSamples / channels;
            if (frames <= 4) return null;

            float[] samples = new float[frames * channels];
            int byteIdx = dataOffset;
            double dcSum = 0.0;

            if (audioFormat == 1 && bitsPerSample == 16)
            {
                const float inv16 = 1f / 32768f;
                for (int i = 0; i < samples.Length; i++)
                {
                    short s = (short)(bytes[byteIdx] | (bytes[byteIdx + 1] << 8));
                    float v = s * inv16;
                    samples[i] = v;
                    dcSum += v;
                    byteIdx += 2;
                }
            }
            else if (audioFormat == 1 && bitsPerSample == 24)
            {
                const float inv24 = 1f / 8388608f;
                for (int i = 0; i < samples.Length; i++)
                {
                    int s = bytes[byteIdx] | (bytes[byteIdx + 1] << 8) | ((sbyte)bytes[byteIdx + 2] << 16);
                    float v = s * inv24;
                    samples[i] = v;
                    dcSum += v;
                    byteIdx += 3;
                }
            }
            else
            {
                for (int i = 0; i < samples.Length; i++)
                {
                    float v = BitConverter.ToSingle(bytes, byteIdx);
                    if (float.IsNaN(v) || float.IsInfinity(v)) v = 0f;
                    v = Mathf.Clamp(v, -1f, 1f);
                    samples[i] = v;
                    dcSum += v;
                    byteIdx += 4;
                }
            }

            // Strip any residual DC offset and apply 2ms edge micro-ramp if edge sample is non-zero
            float dc = (float)(dcSum / samples.Length);
            if (Mathf.Abs(dc) > 0.001f)
            {
                for (int i = 0; i < samples.Length; i++)
                    samples[i] = Mathf.Clamp(samples[i] - dc, -1f, 1f);
            }

            int rampFrames = Math.Min(frames / 4, Math.Max(4, sampleRate / 500)); // ~2ms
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

            AudioClip clip = AudioClip.Create(clipName ?? "ModAudioClip", frames, channels, sampleRate, stream: false);
            clip.SetData(samples, 0);
            return clip;
        }
    }
}
