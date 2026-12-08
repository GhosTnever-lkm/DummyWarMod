using System;
using System.IO;
using UnityEngine;

namespace DummyWarMod.Audio
{
    /// <summary>
    /// Pure-C# RIFF/WAV PCM-16 reader -> Unity AudioClip (works 100% on stripped Unity 2022.3
    /// without UnityWebRequestAudioModule or external codecs!).
    /// </summary>
    public static class WavLoader
    {
        public static AudioClip LoadFromFile(string path, string clipName = null)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            byte[] data = File.ReadAllBytes(path);
            return LoadFromBytes(data, clipName ?? Path.GetFileNameWithoutExtension(path));
        }

        public static AudioClip LoadFromBytes(byte[] bytes, string clipName)
        {
            if (bytes == null || bytes.Length < 44) return null;
            // Verify "RIFF" and "WAVE"
            if (bytes[0] != 'R' || bytes[1] != 'I' || bytes[2] != 'F' || bytes[3] != 'F') return null;
            if (bytes[8] != 'W' || bytes[9] != 'A' || bytes[10] != 'V' || bytes[11] != 'E') return null;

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

                pos += chunkSize + (chunkSize & 1); // RIFF word alignment
            }

            if (dataOffset < 0 || dataSize <= 0 || bitsPerSample != 16 || channels < 1 || sampleRate < 4000)
                return null;

            int sampleCount = dataSize / 2;
            int frames = sampleCount / channels;
            if (frames <= 0) return null;

            float[] samples = new float[sampleCount];
            const float inv = 1f / 32768f;
            int byteIdx = dataOffset;
            for (int i = 0; i < sampleCount; i++)
            {
                short s = (short)(bytes[byteIdx] | (bytes[byteIdx + 1] << 8));
                samples[i] = s * inv;
                byteIdx += 2;
            }

            AudioClip clip = AudioClip.Create(clipName ?? "VoiceClip", frames, channels, sampleRate, stream: false);
            clip.SetData(samples, 0);
            return clip;
        }
    }
}
