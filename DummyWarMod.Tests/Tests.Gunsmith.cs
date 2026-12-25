using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using DummyWarMod.Simulation;

namespace DummyWarMod.Tests
{
    internal static partial class Program
    {
        private static readonly int[][] gunsmithPrices =
        {
            OperatorLoadoutModel.OpticPricesRub, OperatorLoadoutModel.MuzzlePricesRub, OperatorLoadoutModel.GripPricesRub, OperatorLoadoutModel.LaserPricesRub,
            OperatorLoadoutModel.FlashlightPricesRub, OperatorLoadoutModel.MagAmmoPricesRub, OperatorLoadoutModel.FinishPricesRub, OperatorLoadoutModel.BarrelPricesRub,
            OperatorLoadoutModel.StockPricesRub, OperatorLoadoutModel.HandguardPricesRub, OperatorLoadoutModel.AccessoryPricesRub
        };

        private static void SetSlot(OperatorProfile p, int slot, int option)
        {
            switch (slot)
            {
                case GunsmithModuleModel.Optic: p.Optic = option; break;
                case GunsmithModuleModel.Muzzle: p.Muzzle = option; break;
                case GunsmithModuleModel.Grip: p.Grip = option; break;
                case GunsmithModuleModel.Laser: p.Laser = option; break;
                case GunsmithModuleModel.Flashlight: p.Flashlight = option; break;
                case GunsmithModuleModel.MagAmmo: p.MagAmmo = option; break;
                case GunsmithModuleModel.Barrel: p.Barrel = option; break;
                case GunsmithModuleModel.Stock: p.Stock = option; break;
                case GunsmithModuleModel.Handguard: p.Handguard = option; break;
                case GunsmithModuleModel.Accessory: p.Accessory = option; break;
            }
        }

        private static OperatorProfile BareGun()
        {
            var p = new OperatorProfile();
            for (int s = 0; s < GunsmithModuleModel.SlotCount; s++) SetSlot(p, s, 0);
            return p;
        }

        private static void TestGunsmithCatalogue()
        {
            foreach (GunsmithModule m in GunsmithModuleModel.All)
            {
                Assert(m.Index < gunsmithPrices[m.Slot].Length, $"Slot {m.Slot} has a gap before option {m.Index}");
                Assert(gunsmithPrices[m.Slot][m.Index] == m.PriceRub && (m.PriceRub > 0 || m.Index == 0), $"Slot {m.Slot} option {m.Index} has no price");
                Assert(m.Slot == GunsmithModuleModel.Optic || (m.NameRu.Length > 1 && m.NameEn.Length > 1), $"Slot {m.Slot} option {m.Index} has no name");
                Assert(GunsmithModuleModel.All.Count(o => o.Slot == m.Slot && o.Index == m.Index) == 1, "Duplicate module");

                OperatorProfile p = BareGun();
                SetSlot(p, m.Slot, m.Index);
                var store = new OperatorPresetStoreData();
                store.EnsureSlots();
                store.Slots[0] = p;
                OperatorProfile loaded = OperatorLoadoutModel.DeserializeStore(OperatorLoadoutModel.SerializeStore(store)).Slots[0];
                Assert(OperatorLoadoutModel.SlotOption(loaded, m.Slot) == m.Index, $"Slot {m.Slot} option {m.Index} is lost on save");
                var decoded = new OperatorProfile();
                Assert(OperatorLoadoutModel.TryApplyBuildCode(OperatorLoadoutModel.EncodeBuildCode(p), decoded)
                    && OperatorLoadoutModel.SlotOption(decoded, m.Slot) == m.Index, $"Slot {m.Slot} option {m.Index} is lost in the build code");
            }
            var old = new OperatorProfile { Accessory = 3 };
            Assert(OperatorLoadoutModel.TryApplyBuildCode("AK12-D11011-0210", old) && old.Optic == 13 && old.Stock == 2 && old.Accessory == 0, "Codes shared before the accessory slot must still load");
        }

        private static void TestGunsmithTradeoffs()
        {
            OperatorStatSummary bare = OperatorLoadoutModel.EvaluateStats(BareGun());
            foreach (GunsmithModule m in GunsmithModuleModel.All)
            {
                if (m.Index == 0) continue;
                OperatorProfile p = BareGun();
                SetSlot(p, m.Slot, m.Index);
                OperatorStatSummary s = OperatorLoadoutModel.EvaluateStats(p);
                bool better = m.Recoil < 1f || m.Dispersion < 1f || m.Velocity > 1f || m.Loudness < 1f || m.Reload < 1f || m.Magazine > 1f || m.Handling < 1f || m.FireRate > 1f || m.MassKg < 0f || m.SightAccuracy > 0f
                    || m.Slot == GunsmithModuleModel.Laser || m.Slot == GunsmithModuleModel.Flashlight;
                Assert(better, $"Slot {m.Slot} option {m.Index} gives nothing");
                if (m.Recoil < 1f) Assert(s.VerticalRecoilControl > bare.VerticalRecoilControl, $"Card hides recoil change {m.NameRu}");
                if (m.Recoil > 1f) Assert(s.VerticalRecoilControl < bare.VerticalRecoilControl, $"Card hides recoil penalty {m.NameRu}");
                if (m.Dispersion < 1f) Assert(s.Accuracy > bare.Accuracy, $"Card hides accuracy {m.NameRu}");
                if (m.Suppressor) Assert(s.Stealth > bare.Stealth + 30f, $"Suppressor is not quiet {m.NameRu}");
                Assert(!float.IsNaN(s.TotalMassKg) && s.TotalMassKg > 0.6f, "Mass broke");
            }
        }

        private static void TestGunsmithAutoBuild()
        {
            Func<int, int> count = s => gunsmithPrices[s].Length;
            Func<int, int, bool> fits = (s, o) => !(s == GunsmithModuleModel.Muzzle && o == 10) && !(s == GunsmithModuleModel.MagAmmo && o >= 7);
            Func<OperatorProfile, OperatorStatSummary> eval = p => OperatorLoadoutModel.EvaluateStats(p);
            foreach (GunsmithGoal goal in Enum.GetValues(typeof(GunsmithGoal)))
            {
                OperatorProfile p = BareGun();
                float before = GunsmithAutoBuild.Score(eval(p), goal);
                GunsmithAutoBuild.Build(p, goal, count, fits, SetSlot, eval);
                Assert(GunsmithAutoBuild.Score(eval(p), goal) > before + 5f, $"{goal} build is no better than a bare gun");
                for (int s = 0; s < GunsmithModuleModel.SlotCount; s++) Assert(fits(s, OperatorLoadoutModel.SlotOption(p, s)), $"{goal} chose an incompatible part in slot {s}");
                if (goal == GunsmithGoal.Stealth) Assert(eval(p).Stealth > 70f, "Stealth build must be quiet");
            }
            var rng = new Random(7);
            for (int i = 0; i < 200; i++)
            {
                OperatorProfile p = BareGun();
                GunsmithAutoBuild.Randomize(p, rng, count, fits, SetSlot);
                for (int s = 0; s < GunsmithModuleModel.SlotCount; s++) Assert(fits(s, OperatorLoadoutModel.SlotOption(p, s)), "Random build chose an incompatible part");
            }
        }

        private static void TestGunsmithModels()
        {
            string mod = FindModSourceDirectory();
            string dir = Path.Combine(mod, "..", "..", "DummyWar Alpha 0.0.5 Hotfix1", "BepInEx", "plugins", "DummyWarMod", "Assets", "Attachments");
            string defs = File.ReadAllText(Path.Combine(mod, "Weapons", "AttachmentDefinitions.cs"));
            string[] enums = { "OpticType", "MuzzleType", "GripType", "LaserType", "FlashlightType", null, null, "BarrelType", "StockType", "HandguardType", "AccessoryType" };
            string[] keys = { "optic", "muzzle", "grip", "laser", "flashlight", null, null, "barrel", "stock", "handguard", "accessory" };
            foreach (GunsmithModule m in GunsmithModuleModel.All)
            {
                if (m.Index == 0 || enums[m.Slot] == null) continue;
                string body = Regex.Match(defs, "enum " + enums[m.Slot] + @"\s*\{(.*?)\}", RegexOptions.Singleline).Groups[1].Value;
                string name = Regex.Match(body, @"(\w+) = " + m.Index + @"\b").Groups[1].Value;
                Assert(name.Length > 0, $"{enums[m.Slot]} has no value {m.Index}");
                CheckAttachmentMesh(Path.Combine(dir, $"att_dw_{keys[m.Slot]}_{name.ToLowerInvariant()}.dwmesh"));
            }
            CheckAttachmentMesh(Path.Combine(dir, "att_dw_mag_drum.dwmesh"));
        }

        private static void CheckAttachmentMesh(string path)
        {
            Assert(File.Exists(path), "Missing model " + Path.GetFileName(path) + " (run ModelArt/attachments.py --install)");
            using (var r = new BinaryReader(File.OpenRead(path)))
            {
                Assert(r.ReadUInt32() == 0x314D5744, "Bad header " + path);
                uint parts = r.ReadUInt32(), triangles = 0;
                Assert(parts >= 2 && parts <= 64, "One flat material: " + path);
                for (int i = 0; i < parts; i++)
                {
                    r.BaseStream.Seek(24, SeekOrigin.Current);
                    uint count = r.ReadUInt32();
                    Assert(count >= 3 && count <= 65000 && count % 3 == 0, "Loader would reject " + path);
                    triangles += count / 3;
                    for (int k = 0; k < count * 3; k++) Assert(Math.Abs(r.ReadSingle()) < 0.4f, "Vertex outside attachment scale in " + path);
                    r.BaseStream.Seek(count * 20, SeekOrigin.Current);
                }
                Assert(r.BaseStream.Position == r.BaseStream.Length, "Trailing data " + path);
                Assert(triangles > 400 && triangles < 12000, $"{Path.GetFileName(path)}: {triangles} triangles");
            }
        }

        private static void TestGunsmithCapacityAndDrop()
        {
            Assert(GunsmithModuleModel.MagazineCapacity(0, 30) == 30 && GunsmithModuleModel.MagazineCapacity(1, 30) == 45 && GunsmithModuleModel.MagazineCapacity(7, 30) == 60
                && GunsmithModuleModel.MagazineCapacity(8, 30) == 30, "Magazine capacity");
            Assert(GunsmithModuleModel.TryDrop(300f, 900f, out float drop) && Math.Abs(drop - 0.545f) < 0.01f, "Drop at 300 m is about 54 cm at 900 m/s");
            Assert(!GunsmithModuleModel.TryDrop(float.NaN, 900f, out _) && !GunsmithModuleModel.TryDrop(100f, 0f, out _), "Bad input must not reach the HUD");
        }
    }
}
