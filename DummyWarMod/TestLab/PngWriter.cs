using System;
using System.IO;
using System.IO.Compression;
using DummyWarMod.Diagnostics;
using UnityEngine;

namespace DummyWarMod.TestLab
{
    /// <summary>
    /// Pure-C# PNG encoder & Camera screenshot capture that works even when UnityEngine's
    /// ImageConversionModule and ScreenCaptureModule are stripped from DummyWar!
    /// Uses unstripped Texture2D.ReadPixels + GetPixels32 + System.IO.Compression.DeflateStream.
    /// </summary>
    public static class PngWriter
    {
        private static readonly uint[] CrcTable = BuildCrcTable();

        public static bool CaptureCameraToPng(Camera cam, string filePath, int width = 960, int height = 540)
        {
            return CaptureCameraCore(cam, filePath, width, height, false, out _, out _);
        }

        // Gallery publishes files once and inspects the same rendered pixel buffer.
        internal static bool CaptureGalleryCameraToPng(Camera cam, string filePath, int width, int height, out bool uniformRgb, out string digest)
        {
            return CaptureCameraCore(cam, filePath, width, height, true, out uniformRgb, out digest);
        }

        private static bool CaptureCameraCore(Camera cam, string filePath, int width, int height, bool gallery, out bool uniformRgb, out string digest)
        {
            uniformRgb = false;
            digest = null;
            string pending = null;
            if (TestLabConfig.IsHeadless || Application.isBatchMode || cam == null || width <= 0 || height <= 0 || string.IsNullOrEmpty(filePath))
                return false;

            RenderTexture rt = null;
            Texture2D tex = null;
            RenderTexture prevCamTarget = cam.targetTexture;
            RenderTexture prevActive = RenderTexture.active;

            try
            {
                string dir = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                rt = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
                tex = new Texture2D(width, height, TextureFormat.RGB24, false);

                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                tex.Apply(false, false);

                Color32[] pixels = tex.GetPixels32();
                byte[] png = EncodeRgb24Png(pixels, width, height);
                if (gallery)
                {
                    Color32 first = pixels[0];
                    uniformRgb = true;
                    foreach (Color32 p in pixels)
                        if (p.r != first.r || p.g != first.g || p.b != first.b) { uniformRgb = false; break; }
                    using (var sha = System.Security.Cryptography.SHA256.Create())
                        digest = BitConverter.ToString(sha.ComputeHash(png)).Replace("-", "").ToLowerInvariant();
                    pending = filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    File.WriteAllBytes(pending, png);
                    File.Move(pending, filePath);
                    pending = null;
                }
                else File.WriteAllBytes(filePath, png);
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[TestLab] Screenshot capture skipped ({ex.Message})");
                return false;
            }
            finally
            {
                if (cam != null) cam.targetTexture = prevCamTarget;
                RenderTexture.active = prevActive;
                if (rt != null) RenderTexture.ReleaseTemporary(rt);
                if (tex != null) UnityEngine.Object.Destroy(tex);
                if (pending != null)
                {
                    try { File.Delete(pending); }
                    catch (Exception ex) { ModDiagnostics.LogCaught("PngWriter.GalleryTemporary", ex); }
                }
            }
        }

        /// <summary>
        /// Captures the REAL screen backbuffer (what the player actually sees on screen, including RenderScale presenter & UI!).
        /// Must be called after WaitForEndOfFrame().
        /// </summary>
        public static bool CaptureBackbufferToPng(string filePath, out float centerAvgLuma, out float centerNonBlackPct)
        {
            return CaptureBackbufferWithLensStats(filePath, out centerAvgLuma, out centerNonBlackPct, out _, out _);
        }

        public static bool CaptureBackbufferWithLensStats(
            string filePath,
            out float centerAvgLuma,
            out float centerNonBlackPct,
            out float lensStdDev,
            out int lensRange)
        {
            centerAvgLuma = 0f;
            centerNonBlackPct = 0f;
            lensStdDev = 0f;
            lensRange = 0;
            if (TestLabConfig.IsHeadless || Application.isBatchMode || string.IsNullOrEmpty(filePath))
                return false;

            int sw = Screen.width;
            int sh = Screen.height;
            if (sw < 2 || sh < 2)
                return false;
            Texture2D tex = null;
            RenderTexture prevActive = RenderTexture.active;
            try
            {
                string dir = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                RenderTexture.active = null;
                tex = new Texture2D(sw, sh, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, sw, sh), 0, 0, false);
                tex.Apply(false, false);

                Color32[] pixels = tex.GetPixels32();
                // Sample center 3D viewport area (20%..80% X, 25%..75% Y) to detect black 3D screen!
                double sum = 0.0;
                int nonBlack = 0;
                int total = 0;
                int x0 = (int)(sw * 0.20f), x1 = (int)(sw * 0.80f);
                int y0 = (int)(sh * 0.25f), y1 = (int)(sh * 0.75f);
                int step = Mathf.Max(2, sw / 160);
                for (int y = y0; y < y1; y += step)
                {
                    int row = y * sw;
                    for (int x = x0; x < x1; x += step)
                    {
                        Color32 c = pixels[row + x];
                        float l = (c.r + c.g + c.b) / 3f;
                        sum += l;
                        if (l > 5f) nonBlack++;
                        total++;
                    }
                }
                if (total > 0)
                {
                    centerAvgLuma = (float)(sum / total);
                    centerNonBlackPct = (float)nonBlack / total;
                }

                // Measure central 12% x 12% square (inside magnified scope lens) for flat/opaque dead disc detection
                int lx0 = (int)(sw * 0.44f), lx1 = Mathf.Max((int)(sw * 0.56f), lx0 + 1);
                int ly0 = (int)(sh * 0.44f), ly1 = Mathf.Max((int)(sh * 0.56f), ly0 + 1);
                int lStep = Mathf.Max(1, sw / 320);
                double lSum = 0.0, lSumSq = 0.0;
                int lCount = 0;
                int minR = 255, maxR = 0, minG = 255, maxG = 0, minB = 255, maxB = 0;
                for (int y = ly0; y < ly1; y += lStep)
                {
                    int row = y * sw;
                    for (int x = lx0; x < lx1; x += lStep)
                    {
                        Color32 c = pixels[row + x];
                        double lum = (c.r + c.g + c.b) / 3.0;
                        lSum += lum;
                        lSumSq += lum * lum;
                        lCount++;
                        if (c.r < minR) minR = c.r; if (c.r > maxR) maxR = c.r;
                        if (c.g < minG) minG = c.g; if (c.g > maxG) maxG = c.g;
                        if (c.b < minB) minB = c.b; if (c.b > maxB) maxB = c.b;
                    }
                }
                if (lCount > 0)
                {
                    double mean = lSum / lCount;
                    double variance = Math.Max(0.0, lSumSq / lCount - mean * mean);
                    lensStdDev = (float)Math.Sqrt(variance);
                    lensRange = Math.Max(maxR - minR, Math.Max(maxG - minG, maxB - minB));
                }

                byte[] png = EncodeRgb24Png(pixels, sw, sh);
                File.WriteAllBytes(filePath, png);
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[TestLab] Backbuffer capture failed ({ex.Message})");
                return false;
            }
            finally
            {
                RenderTexture.active = prevActive;
                if (tex != null) UnityEngine.Object.Destroy(tex);
            }
        }

        public static float MeasureRenderTextureCenterLuma(RenderTexture rt, out float nonBlackPct)
        {
            nonBlackPct = 0f;
            if (rt == null || rt.width <= 0) return -1f;
            RenderTexture prev = RenderTexture.active;
            Texture2D tex = null;
            try
            {
                int w = rt.width;
                int h = rt.height;
                RenderTexture.active = rt;
                tex = new Texture2D(w, h, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
                tex.Apply(false, false);
                Color32[] pixels = tex.GetPixels32();
                double sum = 0.0;
                int nonBlack = 0, total = 0;
                int x0 = (int)(w * 0.20f), x1 = (int)(w * 0.80f);
                int y0 = (int)(h * 0.25f), y1 = (int)(h * 0.75f);
                int step = Mathf.Max(2, w / 120);
                for (int y = y0; y < y1; y += step)
                {
                    int row = y * w;
                    for (int x = x0; x < x1; x += step)
                    {
                        Color32 c = pixels[row + x];
                        float l = (c.r + c.g + c.b) / 3f;
                        sum += l;
                        if (l > 5f) nonBlack++;
                        total++;
                    }
                }
                if (total > 0) nonBlackPct = (float)nonBlack / total;
                return total > 0 ? (float)(sum / total) : 0f;
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("PngWriter.MeasureLuma", ex);
                return -2f;
            }
            finally
            {
                RenderTexture.active = prev;
                if (tex != null) UnityEngine.Object.Destroy(tex);
            }
        }

        public static byte[] EncodeRgb24Png(Color32[] pixelsBottomUp, int width, int height)
        {
            if (width <= 0 || height <= 0)
                throw new ArgumentOutOfRangeException(nameof(width), $"Invalid PNG dimensions {width}x{height}");
            if (pixelsBottomUp == null || pixelsBottomUp.Length < width * height)
                throw new ArgumentException("Pixel buffer is null or smaller than width*height", nameof(pixelsBottomUp));

            // Build raw PNG scanlines (top-down, filter byte 0 per row)
            int stride = 1 + width * 3;
            byte[] raw = new byte[stride * height];
            for (int y = 0; y < height; y++)
            {
                int srcRow = (height - 1 - y) * width;
                int dstOff = y * stride;
                raw[dstOff++] = 0; // None filter
                for (int x = 0; x < width; x++)
                {
                    Color32 c = pixelsBottomUp[srcRow + x];
                    raw[dstOff++] = c.r;
                    raw[dstOff++] = c.g;
                    raw[dstOff++] = c.b;
                }
            }

            byte[] zlibData = CompressZlib(raw);

            using (var ms = new MemoryStream(zlibData.Length + 128))
            {
                // PNG Signature
                ms.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, 0, 8);

                // IHDR chunk
                byte[] ihdr = new byte[13];
                WriteBE32(ihdr, 0, (uint)width);
                WriteBE32(ihdr, 4, (uint)height);
                ihdr[8] = 8; // bit depth
                ihdr[9] = 2; // color type: Truecolor RGB
                ihdr[10] = 0; // compression
                ihdr[11] = 0; // filter
                ihdr[12] = 0; // interlace
                WriteChunk(ms, "IHDR", ihdr);

                // IDAT chunk
                WriteChunk(ms, "IDAT", zlibData);

                // IEND chunk
                WriteChunk(ms, "IEND", Array.Empty<byte>());

                return ms.ToArray();
            }
        }

        private static byte[] CompressZlib(byte[] raw)
        {
            using (var ms = new MemoryStream(raw.Length / 2 + 32))
            {
                // Standard zlib header (CMF=0x78, FLG=0x9C)
                ms.WriteByte(0x78);
                ms.WriteByte(0x9C);
                using (var def = new DeflateStream(ms, System.IO.Compression.CompressionLevel.Fastest, true))
                {
                    def.Write(raw, 0, raw.Length);
                }
                uint adler = Adler32(raw);
                byte[] foot = new byte[4];
                WriteBE32(foot, 0, adler);
                ms.Write(foot, 0, 4);
                return ms.ToArray();
            }
        }

        private static void WriteChunk(Stream s, string type, byte[] data)
        {
            byte[] lenBuf = new byte[4];
            WriteBE32(lenBuf, 0, (uint)data.Length);
            s.Write(lenBuf, 0, 4);

            byte[] typeBytes = new byte[4] { (byte)type[0], (byte)type[1], (byte)type[2], (byte)type[3] };
            s.Write(typeBytes, 0, 4);
            if (data.Length > 0) s.Write(data, 0, data.Length);

            uint crc = 0xFFFFFFFFu;
            crc = UpdateCrc(crc, typeBytes);
            if (data.Length > 0) crc = UpdateCrc(crc, data);
            crc ^= 0xFFFFFFFFu;

            byte[] crcBuf = new byte[4];
            WriteBE32(crcBuf, 0, crc);
            s.Write(crcBuf, 0, 4);
        }

        private static void WriteBE32(byte[] buf, int off, uint val)
        {
            buf[off] = (byte)(val >> 24);
            buf[off + 1] = (byte)(val >> 16);
            buf[off + 2] = (byte)(val >> 8);
            buf[off + 3] = (byte)val;
        }

        private static uint Adler32(byte[] data)
        {
            uint a = 1, b = 0;
            const uint Mod = 65521;
            const int NMax = 5552;
            int i = 0;
            int len = data.Length;
            while (i < len)
            {
                int blockEnd = Math.Min(i + NMax, len);
                for (; i < blockEnd; i++)
                {
                    a += data[i];
                    b += a;
                }
                a %= Mod;
                b %= Mod;
            }
            return (b << 16) | a;
        }

        private static uint[] BuildCrcTable()
        {
            uint[] tbl = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                uint c = n;
                for (int k = 0; k < 8; k++)
                    c = (c & 1) != 0 ? (0xEDB88320u ^ (c >> 1)) : (c >> 1);
                tbl[n] = c;
            }
            return tbl;
        }

        private static uint UpdateCrc(uint crc, byte[] buf)
        {
            for (int i = 0; i < buf.Length; i++)
                crc = CrcTable[(crc ^ buf[i]) & 0xFF] ^ (crc >> 8);
            return crc;
        }
    }
}
