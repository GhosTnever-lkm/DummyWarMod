using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using DummyWarMod.Simulation;

namespace DummyWarMod.Tests
{
    internal static partial class Program
    {
        private static void TestWeaponLodSelection()
        {
            Assert(WeaponLodModel.Select(0, 5f, 2) == 0, "Close gun keeps level 0");
            Assert(WeaponLodModel.Select(0, 20f, 2) == 1, "Mid gun uses level 1");
            Assert(WeaponLodModel.Select(0, 80f, 2) == 2, "Far gun uses level 2");
            Assert(WeaponLodModel.Select(0, 80f, 1) == 1, "Art with one copy never asks for level 2");
            Assert(WeaponLodModel.Select(1, 11f, 2) == 1, "Hysteresis: a gun just inside 12 m stays at level 1");
            Assert(WeaponLodModel.Select(1, 10f, 2) == 0, "Clearly inside returns to level 0");
            Assert(WeaponLodModel.Select(2, 32f, 2) == 2, "Hysteresis on the far edge");
            Assert(WeaponLodModel.Select(2, 30f, 2) == 1, "Far gun walks in to level 1");
            Assert(WeaponLodModel.Select(2, 11f, 2) == 1, "A jump from far to the 12 m band stops at level 1");
            Assert(WeaponLodModel.Select(2, 4f, 2) == 0, "A jump from far to point blank goes straight to level 0");
            Assert(WeaponLodModel.Select(1, float.NaN, 2) == 0, "NaN distance falls back to the close model");
            // No flicker: walking the band edge back and forth changes level at most twice.
            int level = 0, changes = 0;
            for (int i = 0; i < 400; i++)
            {
                float d = 12f + (float)Math.Sin(i * 0.31) * 1.2f;
                int next = WeaponLodModel.Select(level, d, 2);
                if (next != level) changes++;
                level = next;
            }
            Assert(changes <= 2, "Level flickers at the 12 m edge: " + changes + " changes");

            Assert(Math.Abs(WeaponLodModel.FovScale(60f) - 1f) < 1e-4f, "60 degrees is the reference field of view");
            float scoped = WeaponLodModel.EffectiveDistance(80f, 60f, 8f, 1f);
            Assert(WeaponLodModel.Select(2, scoped, 2) == 0, "An 8x scope on a soldier at 80 m shows the close model: " + scoped);
            float zoomed = WeaponLodModel.EffectiveDistance(50f, 15f, 1f, 1f);
            Assert(zoomed < WeaponLodModel.Lod1Distance, "A 15 degree zoom on 50 m reads as close: " + zoomed);
            Assert(WeaponLodModel.EffectiveDistance(20f, 60f, 1f, 1.5f) < WeaponLodModel.EffectiveDistance(20f, 60f, 1f, 0.5f), "A higher LodBias keeps detail further out");
            Assert(WeaponLodModel.EffectiveDistance(-3f, 60f, 1f, 1f) == 0f, "Negative distance clamps to 0");

            Assert(WeaponLodModel.VisitBudget(0, 6) == 0, "Nothing tracked, nothing visited");
            Assert(WeaponLodModel.VisitBudget(3, 6) == 2, "Small battles still visit two guns a frame");
            Assert(WeaponLodModel.VisitBudget(100, 6) == 17, "100 guns: about one sweep every 6 frames");
            Assert(WeaponLodModel.VisitBudget(1, 6) == 1, "Never more visits than guns");
        }

        private static byte[] LodFile(params int[][] levels)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write(WeaponLodFile.Magic); w.Write((uint)levels.Length); w.Write((uint)levels[0].Length);
                foreach (int[] level in levels)
                    foreach (int verts in level)
                    {
                        w.Write((uint)verts);
                        for (int i = 0; i < verts * 8; i++) w.Write(0.001f * (i % 97));
                    }
                return ms.ToArray();
            }
        }

        private static void TestWeaponLodFile()
        {
            byte[] good = LodFile(new[] { 9, 6, 3 }, new[] { 3, 0, 3 });
            Assert(WeaponLodFile.TryParse(good, 3, out WeaponLodPart[][] parts, out string err), "Valid DWL1 rejected: " + err);
            Assert(parts.Length == 2 && parts[0].Length == 3, "Level/submesh layout");
            Assert(parts[1][1] == null, "Zero vertices = part hidden at that level");
            Assert(parts[0][0].VertexCount == 9 && parts[0][0].Uvs.Length == 18, "Vertex arrays sized from the count");
            Assert(Math.Abs(parts[0][0].Normals[0] - 0.001f * 27) < 1e-6f, "Normals follow the 9*3 positions");
            Assert(WeaponLodFile.Triangles(parts[0]) == 6 && WeaponLodFile.Triangles(parts[1]) == 2, "Triangle totals");

            Assert(!WeaponLodFile.TryParse(good, 4, out _, out err) && err.Contains("submesh"), "Submesh count must match the body");
            byte[] bad = (byte[])good.Clone(); bad[0] = (byte)'X';
            Assert(!WeaponLodFile.TryParse(bad, 3, out _, out _), "Wrong magic rejected");
            Assert(!WeaponLodFile.TryParse(good.AsSpan(0, good.Length - 5).ToArray(), 3, out _, out _), "Truncated file rejected");
            byte[] longer = new byte[good.Length + 4]; good.CopyTo(longer, 0);
            Assert(!WeaponLodFile.TryParse(longer, 3, out _, out err) && err == "trailing bytes", "Trailing bytes rejected");
            byte[] nan = (byte[])good.Clone(); BitConverter.GetBytes(float.NaN).CopyTo(nan, 16 + 4);
            Assert(!WeaponLodFile.TryParse(nan, 3, out _, out err) && err.Contains("finite"), "NaN rejected");
            Assert(!WeaponLodFile.TryParse(LodFile(new[] { 4 }), 1, out _, out _), "Vertex count must be a triangle list");
            Assert(!WeaponLodFile.TryParse(LodFile(new[] { 0, 0 }), 2, out _, out err) && err.StartsWith("empty"), "An all-hidden level is damage, not art");
            Assert(!WeaponLodFile.TryParse(null, 1, out _, out _), "Null input");
        }

        /// <summary>Generated ModelArt levels, when ModelArt/staging exists (run generate.py and attachments.py first).</summary>
        private static void TestWeaponLodArt()
        {
            string staging = Path.Combine(FindModSourceDirectory(), "..", "ModelArt", "staging");
            if (!Directory.Exists(staging))
            {
                Console.WriteLine("    (ModelArt/staging absent: generated level checks skipped)");
                return;
            }
            int checkedFiles = 0;
            foreach (string body in Directory.GetFiles(staging, "*.dwmesh"))
            {
                string lod = Path.ChangeExtension(body, ".dwlod");
                string name = Path.GetFileName(body);
                bool weapon = name.StartsWith("weapon_", StringComparison.Ordinal);
                if (!weapon && !name.StartsWith("att_dw_", StringComparison.Ordinal)) continue;
                Assert(File.Exists(lod), "No distance levels for " + name);
                byte[] data = File.ReadAllBytes(body);
                int subs = BitConverter.ToInt32(data, 4), pos = 8, close = 0;
                var counts = new int[subs];
                for (int s = 0; s < subs; s++)
                {
                    counts[s] = BitConverter.ToInt32(data, pos + 24);
                    close += counts[s] / 3;
                    pos += 28 + counts[s] * 32;
                }
                Assert(WeaponLodFile.TryParse(File.ReadAllBytes(lod), subs, out WeaponLodPart[][] parts, out string err), name + ": " + err);
                Assert(parts.Length == 2, name + " should carry two distance levels");
                int mid = WeaponLodFile.Triangles(parts[0]), far = WeaponLodFile.Triangles(parts[1]);
                Assert(mid <= close && far <= mid && far <= close * 0.7, $"{name}: levels must get lighter ({close}/{mid}/{far})");
                if (weapon)
                {
                    Assert(mid <= close * 0.62 && far <= close * 0.25, $"{name}: level budget 62% / 25% ({close}/{mid}/{far})");
                    // Magazine: ART1 footer index; it must stay visible at every level, or reloads would show an empty well.
                    int tag = data[pos + 4];
                    if (tag < subs) foreach (var level in parts) Assert(level[tag] != null, name + ": magazine vanishes at a level");
                    int drawn = 0; foreach (var p in parts[1]) if (p != null) drawn++;
                    Assert(drawn <= Math.Max(3, subs - 3), $"{name}: far level should fold trims into fewer draws ({drawn}/{subs})");
                }
                checkedFiles++;
            }
            Assert(checkedFiles >= 26, "Expected all ModelArt weapons in staging, found " + checkedFiles);
        }

        /// <summary>Static guards: the runtime swapper allocates nothing per frame and keeps other systems' meshes.</summary>
        private static void TestWeaponLodRuntimeGuards()
        {
            string mod = FindModSourceDirectory();
            string sys = File.ReadAllText(Path.Combine(mod, "Weapons", "WeaponLodSystem.cs"));
            string update = Regex.Match(sys, @"private void Update\(\)\s*\{(.*?)\n        \}", RegexOptions.Singleline).Groups[1].Value;
            Assert(update.Length > 200, "Update body not found");
            Assert(!Regex.IsMatch(update, @"\bnew\s+[A-Z]") && !update.Contains("GetComponent") && !update.Contains("FindObject"),
                "WeaponLodSystem.Update must not allocate or search the scene");
            Assert(sys.Contains("if (!s.Chain.Contains(current)) continue;"), "A mesh replaced by the stripper or drum must stay untouched");
            Assert(sys.Contains("HiddenByLod") && sys.Contains("ShadowsByLod"), "Only renderers this system hid or unshadowed may be restored by it");
            Assert(Regex.IsMatch(sys, @"Patch_Attachments_Track[\s\S]*Prefix\(CarriedRifle rifle\) => RestoreFull"), "Attachments must see the close meshes");
            string loader = File.ReadAllText(Path.Combine(mod, "Weapons", "ExternalWeaponMeshLoader.cs"));
            Assert(loader.Contains("WeaponLodSystem.Queue(") && loader.Contains("WeaponLodSystem.ClearRegistry();"), "Loader queues levels and clears them with its cache");
            Assert(loader.Contains("enableInstancing = true"), "Weapon materials are GPU-instanced");
        }
    }
}
