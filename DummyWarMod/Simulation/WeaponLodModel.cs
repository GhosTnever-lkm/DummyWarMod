using System;
using System.IO;

namespace DummyWarMod.Simulation
{
    /// <summary>
    /// Distance levels for weapon and attachment art (no UnityEngine).
    /// Level 0 is the close-up model, 1 the mid-range copy (~45% triangles), 2 the far copy
    /// (~12% triangles, trim finishes folded into the body, no shadow).
    /// The switch distance is measured in screen terms: a zoomed camera or a live scope
    /// keeps the close model on a far target.
    /// </summary>
    public static class WeaponLodModel
    {
        /// <summary>Beyond this many metres (at a 60 degree vertical field of view) a gun uses level 1.</summary>
        public const float Lod1Distance = 12f;
        /// <summary>Beyond this many metres a gun uses level 2.</summary>
        public const float Lod2Distance = 35f;
        /// <summary>Fraction of a threshold a gun must come back inside before it returns to the finer level.</summary>
        public const float Hysteresis = 0.12f;

        private const float Tan30 = 0.57735027f;
        private const float DegToRad = 0.0174532925f;

        /// <summary>How much larger than at 60 degrees an object appears at this vertical field of view (inverted).</summary>
        public static float FovScale(float verticalFovDegrees)
        {
            if (float.IsNaN(verticalFovDegrees) || verticalFovDegrees <= 0f) return 1f;
            float fov = Math.Min(170f, Math.Max(1f, verticalFovDegrees));
            float scale = (float)Math.Tan(fov * 0.5f * DegToRad) / Tan30;
            return Math.Min(3f, Math.Max(0.02f, scale));
        }

        /// <summary>
        /// Distance at which the gun would look as big at 60 degrees, no zoom and LOD bias 1.
        /// magnifying: a live scope's magnification (1 when none). lodBias: QualitySettings.lodBias.
        /// </summary>
        public static float EffectiveDistance(float metres, float verticalFovDegrees, float magnifying, float lodBias)
        {
            if (float.IsNaN(metres) || float.IsInfinity(metres) || metres < 0f) return 0f;
            float zoom = float.IsNaN(magnifying) || magnifying < 1f ? 1f : Math.Min(64f, magnifying);
            float bias = float.IsNaN(lodBias) || lodBias <= 0.05f ? 1f : Math.Min(8f, lodBias);
            return metres * FovScale(verticalFovDegrees) / (zoom * bias);
        }

        /// <summary>Level for this distance, keeping the current one inside the hysteresis band. maxLevel = coarsest level the art has.</summary>
        public static int Select(int current, float effectiveDistance, int maxLevel)
        {
            if (maxLevel <= 0 || float.IsNaN(effectiveDistance)) return 0;
            maxLevel = Math.Min(2, maxLevel);
            current = Math.Max(0, Math.Min(maxLevel, current));
            int target = effectiveDistance >= Lod2Distance ? 2 : effectiveDistance >= Lod1Distance ? 1 : 0;
            target = Math.Min(target, maxLevel);
            if (target < current)
            {
                // Coming closer: only step in once clearly inside the finer band.
                float edge = current == 2 ? Lod2Distance : Lod1Distance;
                if (effectiveDistance > edge * (1f - Hysteresis)) return current;
                if (current == 2 && target == 0 && effectiveDistance > Lod1Distance * (1f - Hysteresis)) return Math.Min(1, maxLevel);
            }
            return target;
        }

        /// <summary>How many tracked guns to re-check this frame, so each is seen about every <paramref name="framesPerSweep"/> frames.</summary>
        public static int VisitBudget(int tracked, int framesPerSweep)
        {
            if (tracked <= 0) return 0;
            int frames = Math.Max(1, framesPerSweep);
            return Math.Min(tracked, Math.Max(2, (tracked + frames - 1) / frames));
        }
    }

    /// <summary>One submesh of one level: non-indexed triangle list, metres, like the DWM1 body.</summary>
    public sealed class WeaponLodPart
    {
        public float[] Positions; // x,y,z per vertex
        public float[] Normals;   // x,y,z per vertex
        public float[] Uvs;       // u,v per vertex
        public int VertexCount => Positions == null ? 0 : Positions.Length / 3;
    }

    /// <summary>
    /// `.dwlod` reader (magic "DWL1"), written by ModelArt/generate.py and attachments.py next to the `.dwmesh` body:
    ///   4 bytes "DWL1", uint32 levelCount, uint32 submeshCount (must equal the body's),
    ///   per level, per submesh: uint32 vertCount (0 = that part is hidden at this level),
    ///   then vertCount*3 float positions, vertCount*3 float normals, vertCount*2 float uvs.
    /// </summary>
    public static class WeaponLodFile
    {
        public const uint Magic = 0x314C5744; // "DWL1"
        public const int MaxLevels = 4;
        public const int MaxVertices = 65000;

        /// <summary>Parts[level][submesh]; null entry = hidden at that level. Returns false with a reason on any damage.</summary>
        public static bool TryParse(byte[] data, int expectedSubmeshes, out WeaponLodPart[][] parts, out string error)
        {
            parts = null;
            error = null;
            if (data == null || data.Length < 12) { error = "too short"; return false; }
            try
            {
                using (var ms = new MemoryStream(data, false))
                using (var br = new BinaryReader(ms))
                {
                    if (br.ReadUInt32() != Magic) { error = "not DWL1"; return false; }
                    uint levels = br.ReadUInt32(), subs = br.ReadUInt32();
                    if (levels == 0 || levels > MaxLevels) { error = "bad level count " + levels; return false; }
                    if (subs != expectedSubmeshes || subs == 0 || subs > 64) { error = "submesh count " + subs + " != " + expectedSubmeshes; return false; }
                    var result = new WeaponLodPart[levels][];
                    for (int l = 0; l < levels; l++)
                    {
                        result[l] = new WeaponLodPart[subs];
                        bool any = false;
                        for (int s = 0; s < subs; s++)
                        {
                            if (ms.Length - ms.Position < 4) { error = "truncated header"; return false; }
                            uint n = br.ReadUInt32();
                            if (n == 0) continue;
                            if (n % 3 != 0 || n > MaxVertices) { error = "bad vertex count " + n; return false; }
                            if (ms.Length - ms.Position < (long)n * 32L) { error = "truncated vertices"; return false; }
                            var part = new WeaponLodPart { Positions = Read(br, n * 3), Normals = Read(br, n * 3), Uvs = Read(br, n * 2) };
                            if (part.Positions == null || part.Normals == null || part.Uvs == null) { error = "non-finite value"; return false; }
                            result[l][s] = part;
                            any = true;
                        }
                        if (!any) { error = "empty level " + (l + 1); return false; }
                    }
                    if (ms.Position != ms.Length) { error = "trailing bytes"; return false; }
                    parts = result;
                    return true;
                }
            }
            catch (EndOfStreamException) { error = "truncated"; return false; }
        }

        private static float[] Read(BinaryReader br, uint count)
        {
            // Block copy (little-endian file, little-endian x64), then one finiteness pass.
            byte[] raw = br.ReadBytes((int)count * 4);
            if (raw.Length != count * 4) throw new EndOfStreamException();
            var a = new float[count];
            Buffer.BlockCopy(raw, 0, a, 0, raw.Length);
            for (int i = 0; i < a.Length; i++)
                if (float.IsNaN(a[i]) || float.IsInfinity(a[i])) return null;
            return a;
        }

        /// <summary>Total triangles per level, for logs and tests.</summary>
        public static int Triangles(WeaponLodPart[] level)
        {
            int t = 0;
            if (level != null) foreach (var p in level) if (p != null) t += p.VertexCount / 3;
            return t;
        }
    }
}
