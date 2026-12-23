using System;
using System.Runtime.InteropServices;
using DummyWarMod.Diagnostics;

namespace DummyWarMod.TestLab
{
    /// <summary>
    /// Accurate Win32 process RAM (WorkingSet MB) and CPU time via kernel32.dll.
    /// Needed because Mono 6.13's Process.WorkingSet64 returns 0 on Windows!
    /// </summary>
    public static class NativeMetrics
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct PROCESS_MEMORY_COUNTERS
        {
            public uint cb;
            public uint PageFaultCount;
            public UIntPtr PeakWorkingSetSize;
            public UIntPtr WorkingSetSize;
            public UIntPtr QuotaPeakPagedPoolUsage;
            public UIntPtr QuotaPagedPoolUsage;
            public UIntPtr QuotaPeakNonPagedPoolUsage;
            public UIntPtr QuotaNonPagedPoolUsage;
            public UIntPtr PagefileUsage;
            public UIntPtr PeakPagefileUsage;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FILETIME
        {
            public uint dwLowDateTime;
            public uint dwHighDateTime;
            public ulong ToUInt64() => ((ulong)dwHighDateTime << 32) | dwLowDateTime;
        }

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool K32GetProcessMemoryInfo(IntPtr hProcess, out PROCESS_MEMORY_COUNTERS counters, uint size);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetProcessTimes(IntPtr hProcess, out FILETIME creation, out FILETIME exit, out FILETIME kernel, out FILETIME user);

        private static readonly uint PmcSize = (uint)Marshal.SizeOf(typeof(PROCESS_MEMORY_COUNTERS));

        public static float GetWorkingSetMb()
        {
            try
            {
                PROCESS_MEMORY_COUNTERS pmc;
                pmc.cb = PmcSize;
                if (K32GetProcessMemoryInfo(GetCurrentProcess(), out pmc, pmc.cb))
                {
                    return (float)(pmc.WorkingSetSize.ToUInt64() / (1024.0 * 1024.0));
                }
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("NativeMetrics.WorkingSet", ex);
            }
            return GC.GetTotalMemory(false) / (1024f * 1024f);
        }

        public static double GetProcessCpuSeconds()
        {
            try
            {
                if (GetProcessTimes(GetCurrentProcess(), out _, out _, out FILETIME kernel, out FILETIME user))
                {
                    // FILETIME units are 100-nanosecond intervals
                    return (kernel.ToUInt64() + user.ToUInt64()) * 1e-7;
                }
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("NativeMetrics.ProcessCpu", ex);
            }
            return 0.0;
        }

        public static int Fnv1aHash(string text)
        {
            unchecked
            {
                uint h = 2166136261u;
                if (text != null)
                {
                    for (int i = 0; i < text.Length; i++)
                    {
                        h ^= text[i];
                        h *= 16777619u;
                    }
                }
                return (int)(h & 0x7FFFFFFFu);
            }
        }
    }
}
