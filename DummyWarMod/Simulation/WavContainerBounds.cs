namespace DummyWarMod.Simulation
{
    /// <summary>Validated RIFF/WAVE format and data-chunk bounds; no sample decoding.</summary>
    public readonly struct WavContainerMetadata
    {
        public readonly int AudioFormat;
        public readonly int Channels;
        public readonly int SampleRate;
        public readonly int BitsPerSample;
        public readonly int DataOffset;
        public readonly int DataSize;
        public readonly int FrameCount;

        internal WavContainerMetadata(int format, int channels, int rate, int bits, int offset, int size, int frames)
        {
            AudioFormat = format;
            Channels = channels;
            SampleRate = rate;
            BitsPerSample = bits;
            DataOffset = offset;
            DataSize = size;
            FrameCount = frames;
        }
    }

    /// <summary>Pure metadata reader for the existing supported WAV container formats.</summary>
    public static class WavContainerBounds
    {
        private static bool MatchTag(byte[] bytes, int p, char a, char b, char c, char d)
            => bytes[p] == (byte)a && bytes[p + 1] == (byte)b && bytes[p + 2] == (byte)c && bytes[p + 3] == (byte)d;

        private static int ReadU16(byte[] bytes, int p)
            => bytes[p] | (bytes[p + 1] << 8);

        private static uint ReadU32(byte[] bytes, int p)
            => (uint)bytes[p] | ((uint)bytes[p + 1] << 8) | ((uint)bytes[p + 2] << 16) | ((uint)bytes[p + 3] << 24);

        /// <summary>Reject truncated declared chunks rather than silently shortening the data.</summary>
        public static bool TryParse(byte[] bytes, out WavContainerMetadata metadata)
        {
            metadata = default;
            if (bytes == null || bytes.Length < 44 ||
                !MatchTag(bytes, 0, 'R', 'I', 'F', 'F') || !MatchTag(bytes, 8, 'W', 'A', 'V', 'E'))
                return false;

            long riffEnd = 8L + ReadU32(bytes, 4);
            if (riffEnd < 12L || riffEnd > bytes.Length) return false;
            int end = (int)riffEnd;
            bool hasFmt = false;
            int format = 0, channels = 0, bits = 0, dataOffset = -1, dataSize = 0;
            uint rate = 0;

            int pos = 12;
            while (end - pos >= 8)
            {
                bool isFmt = MatchTag(bytes, pos, 'f', 'm', 't', ' ');
                bool isData = !isFmt && MatchTag(bytes, pos, 'd', 'a', 't', 'a');
                uint declared = ReadU32(bytes, pos + 4);
                pos += 8;
                // Check the unsigned size before conversion, against the RIFF logical end.
                if (declared > (uint)(end - pos)) return false;
                int size = (int)declared;

                if (isFmt)
                {
                    if (size < 16) return false;
                    format = ReadU16(bytes, pos);
                    channels = ReadU16(bytes, pos + 2);
                    rate = ReadU32(bytes, pos + 4);
                    bits = ReadU16(bytes, pos + 14);
                    if (format == 0xFFFE && size >= 40)
                        format = ReadU16(bytes, pos + 24);
                    hasFmt = true;
                }
                else if (isData)
                {
                    dataOffset = pos;
                    dataSize = size;
                }

                // Preserve the first complete fmt/data pair, including data-before-fmt.
                // No additional pad is needed to find a subsequent header in this case.
                if (hasFmt && dataOffset >= 0) break;
                long next = (long)pos + size + (size & 1);
                if (next > end) return false;
                pos = (int)next;
            }

            if (!hasFmt || dataOffset < 0 || dataSize <= 0 || channels < 1 || channels > 2 ||
                rate < 4000u || rate > 192000u) return false;
            bool validPcm = format == 1 && (bits == 8 || bits == 16 || bits == 24 || bits == 32);
            bool validFloat = format == 3 && bits == 32;
            if (!validPcm && !validFloat) return false;
            int frameBytes = (bits / 8) * channels;
            if (frameBytes <= 0 || dataSize % frameBytes != 0) return false;

            metadata = new WavContainerMetadata(format, channels, (int)rate, bits, dataOffset, dataSize,
                dataSize / frameBytes);
            return true;
        }
    }
}
