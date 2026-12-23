using System;

namespace DummyWarMod.Simulation
{
    // Cross-section of the rendered triangles, not a histogram of vertex density.
    // A long quad with no vertices near the mount still provides a valid surface.
    internal sealed class MountSurface
    {
        private readonly float across, start, step, sign;
        private readonly float[] samples = new float[9];
        private readonly float[] sorted = new float[9];

        public MountSurface(float across, float z, float halfLength, bool maximum)
        {
            this.across = across;
            start = z - halfLength;
            step = halfLength * 0.25f;
            sign = maximum ? 1 : -1;
            for (int i = 0; i < samples.Length; i++) samples[i] = float.NegativeInfinity;
        }

        // Project onto (across, length). Depth is Y for the top/bottom, X for sides.
        public void Add(float ax, float az, float ad, float bx, float bz, float bd, float cx, float cz, float cd)
        {
            if ((az < start && bz < start && cz < start) ||
                (az > start + 8 * step && bz > start + 8 * step && cz > start + 8 * step) ||
                (ax < across && bx < across && cx < across) || (ax > across && bx > across && cx > across)) return;
            bx -= ax; cx -= ax; bz -= az; cz -= az;
            float det = bx * cz - bz * cx;
            if (Math.Abs(det) < 1e-12f) return;
            float x = across - ax;
            for (int i = 0; i < samples.Length; i++)
            {
                float z = start + i * step - az;
                float u = (x * cz - z * cx) / det;
                float v = (z * bx - x * bz) / det;
                if (u < -0.0001f || v < -0.0001f || u + v > 1.0001f) continue;
                float d = sign * (ad + u * (bd - ad) + v * (cd - ad));
                if (d > samples[i]) samples[i] = d;
            }
        }

        public float Read(float fallback)
        {
            int count = 0;
            foreach (float d in samples) if (!float.IsInfinity(d)) sorted[count++] = d;
            if (count == 0) return fallback;
            Array.Sort(sorted, 0, count);
            return sign * sorted[count / 2];
        }
    }
}
