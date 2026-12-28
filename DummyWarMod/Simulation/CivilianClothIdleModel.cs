using System;

namespace DummyWarMod.Simulation
{
    /// <summary>Pure cosmetic envelope for a quiet, individual clothing idle cycle.</summary>
    public static class CivilianClothIdleModel
    {
        public static float EvaluateScale(float elapsed, int cosmeticSeed)
        {
            if (float.IsNaN(elapsed) || float.IsInfinity(elapsed) || elapsed <= 0f)
                return 1f;

            // Stable visual variation; no dependency on the game's random stream.
            uint h = unchecked((uint)cosmeticSeed);
            unchecked
            {
                h ^= h >> 16;
                h *= 0x7feb352du;
                h ^= h >> 15;
                h *= 0x846ca68bu;
                h ^= h >> 16;
            }
            double period = 2.8 + 0.9 * ((h & 0xffffu) / 65535.0);
            double phase = (h >> 16) / 65536.0;
            // Reduce the angle even for very long-running sessions.
            double wave = 0.5 - 0.5 * Math.Cos(2.0 * Math.PI * (elapsed % period / period + phase));
            double fade = Math.Min(1.0, elapsed / 0.4);
            fade = fade * fade * (3.0 - 2.0 * fade);
            return (float)(1.0 + 0.010 * wave * fade);
        }
    }
}
