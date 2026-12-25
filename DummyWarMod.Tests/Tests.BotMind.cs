using System;
using System.Collections.Generic;
using DummyWarMod.Simulation;

namespace DummyWarMod.Tests
{
    internal static partial class Program
    {
        private static void TestTerrainMemory()
        {
            var m = new TerrainMemory();
            float[] rx = new float[192], rz = new float[192];
            int n = m.Plan(0.5f, 0.5f, 0f, 20.5f, 0.5f, 7, 0.5f, 0f, 1500, rx, rz, out bool reached);
            Assert(reached && n >= 19 && n <= 26, $"Unknown ground is assumed open: {n}");
            Assert(!m.KnowsPlace(20f, 0f, 0f), "A place never seen is unknown");

            // A man walks towards a goal behind a U-shaped wall he does not know about, seeing only one metre ahead.
            bool WallAt(int x, int z) => (x == 10 && z >= -8 && z <= 8) || (x >= 4 && x <= 10 && (z == 8 || z == -8));
            int Walk()
            {
                int px = 0, pz = 0, steps = 0, bumps = 0;
                while ((px != 16 || pz != 0) && steps++ < 400)
                {
                    int k = m.Plan(px + 0.5f, pz + 0.5f, 0f, 16.5f, 0.5f, 7, 0.4f, 0f, 3000, rx, rz, out _);
                    Assert(k > 0, "There is always a next step");
                    int tx = (int)Math.Floor(rx[0]), tz = (int)Math.Floor(rz[0]);
                    if (WallAt(tx, tz)) { m.Bump(tx + 0.5f, tz + 0.5f, 0f); bumps++; continue; }
                    px = tx; pz = tz;
                    m.Stand(px + 0.5f, pz + 0.5f, 0f);
                }
                Assert(px == 16 && pz == 0, $"He must find the way round by himself (steps {steps}, bumps {bumps})");
                return bumps;
            }
            // Only the parts of the wall he touched are known, so he may still test a new part, but he learns the way.
            int first = Walk(), later = first, walks = 1;
            while (later > 0 && walks++ < 8) later = Walk();
            Assert(first > 3 && later == 0, $"Experience leads to a clean walk: first {first}, last {later} after {walks} walks");

            var free = new TerrainMemory();
            free.Bump(5.5f, 0.5f, 0f);
            Assert(free.Look(5.5f, 0.5f, 0f) == -1 && free.Look(5.5f, 0.5f, 3.2f) == 0, "Walls of another storey do not count");
            free.Stand(5.5f, 0.5f, 0f);
            Assert(free.Look(5.5f, 0.5f, 0f) == 1, "Walking through clears a wrong note");
            for (int i = 0; i < 9000; i++) free.Stand(i % 120, i / 120 * 1.0f + (i % 3) * 200f, 0f);
            free.ForgetFar(60f, 30f);
            Assert(free.KnownCells < 5600 && free.KnowsPlace(60f, 30f, 0f), $"Far ground is forgotten first: {free.KnownCells}");

            var danger = new TerrainMemory();
            danger.NoteDanger(10f, 0.5f, 100f);
            n = danger.Plan(0.5f, 0.5f, 0f, 20.5f, 0.5f, 7, 1f, 0f, 3000, rx, rz, out _);
            float widest = 0f;
            for (int i = 0; i < n; i++) widest = Math.Max(widest, Math.Abs(rz[i]));
            Assert(widest >= 3f, $"A cautious man goes round the place where he was pinned down: {widest}");

            int different = 0;
            float[] bx = new float[192], bz = new float[192];
            n = new TerrainMemory().Plan(0.5f, 0.5f, 0f, 45.5f, 30.5f, 1, 0.5f, 0f, 4000, bx, bz, out _);
            for (int s = 2; s < 12; s++)
            {
                int k = new TerrainMemory().Plan(0.5f, 0.5f, 0f, 45.5f, 30.5f, s, 0.5f, 0f, 4000, rx, rz, out _);
                float gap = 0f;
                for (int i = 0; i < Math.Min(n, k); i++) gap = Math.Max(gap, Math.Abs(rx[i] - bx[i]) + Math.Abs(rz[i] - bz[i]));
                if (gap > 2.5f) different++;
            }
            Assert(different >= 5, $"Men choose different lines: {different}/10");

            m.SeeOpen(float.NaN, 0f, float.PositiveInfinity, 3f, 0f, float.NaN);
            Assert(m.Plan(float.NaN, 0f, 0f, 5f, 5f, 1, float.NaN, 0f, 500, rx, rz, out _) >= 0, "NaN safe");
        }

        private static void TestBotStyles()
        {
            var styles = new List<BotStyle>();
            var seen = new Dictionary<BotArchetype, BotStyle>();
            for (int i = 0; i < 400; i++)
            {
                int id = 1000 + i * 37;
                BotTraits t = BotPersonalityModel.GenerateTraits(id, false, false);
                BotStyle s = BotStyleModel.Create(id, in t);
                styles.Add(s);
                if (!seen.ContainsKey(t.Archetype)) seen[t.Archetype] = s;
                Assert(s.Pace >= 0.8f && s.Pace <= 1.2f && s.Peek >= 0.35f && s.Peek <= 2.6f && s.Spread >= 0.7f && s.Reaction >= 0.75f
                    && s.EngageRange >= 0.55f && s.EngageRange <= 1.45f, "Style stays human");
            }
            float Spread(Func<BotStyle, float> f)
            {
                float min = float.MaxValue, max = float.MinValue;
                foreach (BotStyle s in styles) { min = Math.Min(min, f(s)); max = Math.Max(max, f(s)); }
                return max / Math.Max(0.01f, min);
            }
            Assert(Spread(s => s.Peek) > 3f && Spread(s => s.StayInCover) > 4f && Spread(s => s.EngageRange) > 1.7f && Spread(s => s.BurstPause) > 2.5f,
                "Differences must be large enough to see");
            BotStyle Of(BotArchetype a)
            {
                BotTraits t = BotPersonalityModel.GenerateTraits(5, false, false);
                t.Archetype = a;
                return BotStyleModel.Create(5, in t);
            }
            Assert(Of(BotArchetype.Coward).StayInCover > Of(BotArchetype.Fanatic).StayInCover * 2f
                && Of(BotArchetype.Coward).Peek > Of(BotArchetype.Fanatic).Peek * 2f
                && Of(BotArchetype.Deceiver).FlankChance > Of(BotArchetype.Coward).FlankChance + 0.5f
                && Of(BotArchetype.Stoic).EngageRange > Of(BotArchetype.Fanatic).EngageRange * 1.4f, "Tempers differ in what they do");
        }
    }
}
