using System;
using DummyWarMod.Simulation;

namespace DummyWarMod.Tests
{
    internal static partial class Program
    {
        private static void TestGenericWavContainerBounds()
        {
            // These are tiny synthetic silent byte fixtures, never external audio files.
            foreach (int channels in new[] { 1, 2 })
            {
                foreach (int bits in new[] { 8, 16, 24, 32 })
                {
                    byte[] silence = GenericWavSilence(channels * (bits / 8) * 6, bits == 8);
                    byte[] complete = GenericWavRiff(
                        GenericWavChunk("fmt ", GenericWavFormat(1, channels, bits)),
                        GenericWavChunk("data", silence));
                    Assert(WavContainerBounds.TryParse(complete, out WavContainerMetadata pcm)
                        && pcm.AudioFormat == 1 && pcm.Channels == channels && pcm.BitsPerSample == bits
                        && pcm.SampleRate == 8000 && pcm.DataOffset == 44 && pcm.DataSize == silence.Length
                        && pcm.FrameCount == 6, "Valid PCM container metadata is preserved");
                }
            }

            foreach (int format in new[] { 1, 3 })
            {
                byte[] extensible = GenericWavRiff(GenericWavChunk("fmt ", GenericWavFormat(format, 2, 32, true)),
                    GenericWavChunk("data", new byte[48]));
                Assert(WavContainerBounds.TryParse(extensible, out WavContainerMetadata ext)
                    && ext.AudioFormat == format && ext.DataOffset == 68 && ext.FrameCount == 6,
                    "Existing extensible PCM/float subformat metadata remains supported");
            }
            byte[] simpleFloat = GenericWavRiff(GenericWavChunk("fmt ", GenericWavFormat(3, 1, 32)),
                GenericWavChunk("data", new byte[24]));
            Assert(WavContainerBounds.TryParse(simpleFloat, out WavContainerMetadata fp)
                && fp.AudioFormat == 3 && fp.FrameCount == 6, "Existing float32 metadata remains supported");

            byte[] fmt = GenericWavChunk("fmt ", GenericWavFormat(1, 1, 16));
            byte[] data = GenericWavChunk("data", new byte[12]);
            byte[] completeMono = GenericWavRiff(fmt, data);
            byte[] withMetadata = GenericWavRiff(GenericWavChunk("JUNK", new byte[3]), fmt, data);
            Assert(WavContainerBounds.TryParse(withMetadata, out WavContainerMetadata padded)
                && padded.DataOffset == 56 && padded.FrameCount == 6, "Odd metadata chunk padding is respected");
            Assert(WavContainerBounds.TryParse(GenericWavRiff(data, fmt), out WavContainerMetadata reverse)
                && reverse.DataOffset == 20 && reverse.FrameCount == 6, "Data-before-fmt remains supported");
            byte[] trailing = new byte[completeMono.Length + 4];
            Array.Copy(completeMono, trailing, completeMono.Length);
            Assert(WavContainerBounds.TryParse(trailing, out WavContainerMetadata tail)
                && tail.DataSize == 12 && tail.FrameCount == 6, "Bytes beyond the declared RIFF are not interpreted");

            byte[] odd = GenericWavSilence(7, true);
            Assert(WavContainerBounds.TryParse(GenericWavRiff(
                GenericWavChunk("fmt ", GenericWavFormat(1, 1, 8)), GenericWavChunk("data", odd)), out WavContainerMetadata oddPadded)
                && oddPadded.DataSize == 7 && oddPadded.FrameCount == 7, "Terminal odd data payload is parsed without its pad");
            Assert(WavContainerBounds.TryParse(GenericWavRiff(
                GenericWavChunk("fmt ", GenericWavFormat(1, 1, 8)), GenericWavChunk("data", odd, null, false)), out WavContainerMetadata oddCompat)
                && oddCompat.FrameCount == 7, "Existing complete terminal odd-data compatibility remains supported");

            // Enough data for six frames used to be accepted despite a larger declared data length.
            Assert(!WavContainerBounds.TryParse(GenericWavRiff(fmt, GenericWavChunk("data", new byte[12], 32u)), out _),
                "Reject declared data length beyond the physically present payload");
            Assert(!WavContainerBounds.TryParse(GenericWavRiff(fmt, GenericWavChunk("data", new byte[12], uint.MaxValue)), out _),
                "Reject oversized unsigned chunk length before narrowing");
            Assert(!WavContainerBounds.TryParse(GenericWavRiff(
                GenericWavChunk("JUNK", new byte[3], uint.MaxValue), fmt, data), out _),
                "Reject oversized metadata chunk");
            Assert(!WavContainerBounds.TryParse(GenericWavRiff(GenericWavChunk("fmt ", new byte[15]), data), out _),
                "Reject undersized format metadata");
            Assert(!WavContainerBounds.TryParse(GenericWavRiff(GenericWavChunk("fmt ", GenericWavFormat(1, 1, 16), 40u), data), out _),
                "Reject truncated declared format chunk");
            Assert(!WavContainerBounds.TryParse(GenericWavRiff(fmt, GenericWavChunk("data", new byte[13])), out _),
                "Reject partial final PCM frame");
            Assert(!WavContainerBounds.TryParse(GenericWavRiff(
                GenericWavChunk("fmt ", GenericWavFormat(1, 2, 16)), GenericWavChunk("data", new byte[22])), out _),
                "Reject partial interleaved frame");
            Assert(!WavContainerBounds.TryParse(GenericWavRiff(fmt, GenericWavChunk("data", Array.Empty<byte>())), out _),
                "Reject empty data");
            Assert(!WavContainerBounds.TryParse(GenericWavRiff(fmt), out _), "Reject missing data chunk");
            Assert(!WavContainerBounds.TryParse(GenericWavRiff(data), out _), "Reject missing format chunk");

            byte[] tooLong = (byte[])completeMono.Clone();
            GenericWavU32(tooLong, 4, (uint)(tooLong.Length - 8 + 1));
            Assert(!WavContainerBounds.TryParse(tooLong, out _), "Reject RIFF declared beyond physical bytes");
            byte[] tooShort = (byte[])completeMono.Clone();
            GenericWavU32(tooShort, 4, (uint)(tooShort.Length - 8 - 2));
            Assert(!WavContainerBounds.TryParse(tooShort, out _), "Reject data extending beyond RIFF logical boundary");
            byte[] hugeRiff = (byte[])completeMono.Clone();
            GenericWavU32(hugeRiff, 4, uint.MaxValue);
            Assert(!WavContainerBounds.TryParse(hugeRiff, out _), "Reject overflowing RIFF extent");
            byte[] wrong = (byte[])completeMono.Clone();
            wrong[8] = 0;
            Assert(!WavContainerBounds.TryParse(wrong, out _), "Reject non-WAVE tag");
            Assert(!WavContainerBounds.TryParse(null, out _) && !WavContainerBounds.TryParse(new byte[12], out _),
                "Reject null and incomplete containers");
        }

        private static byte[] GenericWavSilence(int count, bool unsignedPcm8)
        {
            byte[] bytes = new byte[count];
            if (unsignedPcm8)
                for (int i = 0; i < bytes.Length; i++) bytes[i] = 128;
            return bytes;
        }

        private static void GenericWavU16(byte[] b, int p, int value)
        {
            b[p] = (byte)value;
            b[p + 1] = (byte)(value >> 8);
        }

        private static void GenericWavU32(byte[] b, int p, uint value)
        {
            b[p] = (byte)value;
            b[p + 1] = (byte)(value >> 8);
            b[p + 2] = (byte)(value >> 16);
            b[p + 3] = (byte)(value >> 24);
        }

        private static void GenericWavTag(byte[] b, int p, string tag)
        {
            for (int i = 0; i < 4; i++) b[p + i] = (byte)tag[i];
        }

        private static byte[] GenericWavFormat(int format, int channels, int bits, bool extensible = false)
        {
            byte[] b = new byte[extensible ? 40 : 16];
            int block = channels * (bits / 8);
            GenericWavU16(b, 0, extensible ? 0xFFFE : format);
            GenericWavU16(b, 2, channels);
            GenericWavU32(b, 4, 8000u);
            GenericWavU32(b, 8, (uint)(8000 * block));
            GenericWavU16(b, 12, block);
            GenericWavU16(b, 14, bits);
            if (extensible)
            {
                GenericWavU16(b, 16, 22);
                GenericWavU16(b, 18, bits);
                GenericWavU32(b, 20, channels == 2 ? 3u : 4u);
                GenericWavU32(b, 24, (uint)format);
                byte[] subtypeTail = { 0, 0, 16, 0, 128, 0, 0, 170, 0, 56, 155, 113 };
                Array.Copy(subtypeTail, 0, b, 28, subtypeTail.Length);
            }
            return b;
        }

        private static byte[] GenericWavChunk(string tag, byte[] payload, uint? declaredSize = null, bool pad = true)
        {
            byte[] b = new byte[8 + payload.Length + (pad ? payload.Length & 1 : 0)];
            GenericWavTag(b, 0, tag);
            GenericWavU32(b, 4, declaredSize ?? (uint)payload.Length);
            Array.Copy(payload, 0, b, 8, payload.Length);
            return b;
        }

        private static byte[] GenericWavRiff(params byte[][] chunks)
        {
            int length = 12;
            foreach (byte[] chunk in chunks) length += chunk.Length;
            byte[] b = new byte[length];
            GenericWavTag(b, 0, "RIFF");
            GenericWavU32(b, 4, (uint)(length - 8));
            GenericWavTag(b, 8, "WAVE");
            int p = 12;
            foreach (byte[] chunk in chunks)
            {
                Array.Copy(chunk, 0, b, p, chunk.Length);
                p += chunk.Length;
            }
            return b;
        }
    }
}
