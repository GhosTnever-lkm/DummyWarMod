using System;
using DummyWarMod.Simulation;

namespace DummyWarMod.Tests
{
    internal static partial class Program
    {
        private static float SpeedAt(BulletSpec b, float muzzle, float range)
        {
            float v = muzzle;
            for (float x = 0f; x < range; x += 1f) v *= (float)Math.Exp(-BulletSpecModel.DragPerMeter(b, v, false));
            return v;
        }

        private static void TestRealFlight()
        {
            // Every catalogue calibre has its own loading; ammunition really changes the bullet.
            string[] calibres =
            {
                "5.45×39 mm", "5.45×39 мм 7Н22", "5.56×45 mm", "5.56×45 мм M855A1", "5.56×45 мм NATO", "7.62×54 mmR", "7.62×54 мм R ЛПС",
                "7.62×51 mm", "7.62×51 мм NATO", ".308 Win AP", "7.62×39 мм", "9×39 мм СП-5", "9×39 мм СП-6", "9×19 mm", "9×19 мм +P+",
                "9×18 мм ПМ", ".45 ACP", ".50 Action Express", "4.6×30 мм AP", "5.7×28 мм SS190", ".338 Lapua Magnum", "12.7×99 мм (.50 BMG)",
                "12/76 00 buckshot", "12/76 Картечь", "23×75 мм (4 калибр)"
            };
            foreach (string c in calibres)
                Assert(BulletSpecModel.Resolve(c, 0.004f, AmmoVariantKind.FMJ) != null, "No loading for " + c);
            Assert(BulletSpecModel.Resolve("VOG-25 40 mm", 0.25f, AmmoVariantKind.FMJ) == null
                && BulletSpecModel.Resolve("PG-7V 85 mm", 2.2f, AmmoVariantKind.FMJ) == null, "Grenades keep the game's own flight");
            Assert(BulletSpecModel.Resolve(".50 Action Express", 0.0194f, AmmoVariantKind.FMJ).Key == "50ae", ".50 AE is not .50 BMG");
            Assert(BulletSpecModel.Resolve("9×39 мм СП-5", 0.0168f, AmmoVariantKind.FMJ).Key == "9x39_sp5"
                && BulletSpecModel.Resolve("9×39 мм СП-6", 0.0162f, AmmoVariantKind.FMJ).Key == "9x39_sp6", "SP-5 and SP-6 differ");

            BulletSpec ak = BulletSpecModel.Get("545_7n6"), svd = BulletSpecModel.Get("762x54_7n1"), pm = BulletSpecModel.Get("9x19_fmj");
            float ak300 = SpeedAt(ak, 880f, 300f), svd300 = SpeedAt(svd, 830f, 300f), pm50 = SpeedAt(pm, 360f, 50f);
            Assert(ak300 > 590f && ak300 < 660f, $"7N6 at 300 m: {ak300:0}");
            Assert(svd300 > 600f && svd300 < 670f && svd300 / 830f > ak300 / 880f, $"7N1 at 300 m: {svd300:0}");
            Assert(pm50 > 305f && pm50 < 335f, $"9 mm at 50 m: {pm50:0}");
            float[] drops = new float[81], times = new float[81];
            BulletSpecModel.Tabulate(ak, 880f, 25f, drops, times);
            for (int i = 1; i < 81; i++) Assert(drops[i] > drops[i - 1] && times[i] > times[i - 1], "Tables must grow");
            Assert(drops[12] > 0.65f && drops[12] < 0.95f, $"7N6 drop at 300 m: {drops[12]:0.00}");
            Assert(BulletSpecModel.DragPerMeter(ak, 700f, true) > BulletSpecModel.DragPerMeter(ak, 700f, false) * 3f, "Tumbling brakes");
            Assert(BulletSpecModel.DragPerMeter(ak, float.NaN, false) == 0f, "NaN speed");
        }

        private static void TestRealBarriers()
        {
            BulletSpec lps = BulletSpecModel.Get("762x54_lps"), ps = BulletSpecModel.Get("762x39_ps"), ak = BulletSpecModel.Get("545_7n6"),
                ap = BulletSpecModel.Get("545_7n22"), nine = BulletSpecModel.Get("9x19_fmj"), fifty = BulletSpecModel.Get("50bmg_m33");
            float Steel(BulletSpec b, float v0, float range) => BulletSpecModel.SteelPenetrationMm(b, SpeedAt(b, v0, range), false);
            // Published: LPS holes 6 mm St3 at 520 m, the 7.62x39 steel-core ball at 300 m.
            Assert(Math.Abs(Steel(lps, 828f, 520f) - 6f) < 1.3f, $"LPS 520 m: {Steel(lps, 828f, 520f):0.0} mm");
            Assert(Math.Abs(Steel(ps, 718f, 300f) - 6f) < 1.3f, $"PS 300 m: {Steel(ps, 718f, 300f):0.0} mm");
            float After(BulletSpec b, float v, float m, ObstacleMaterial mat) => BulletSpecModel.SpeedAfterBarrier(b, v, m, mat, 1f, false);
            Assert(After(ak, 880f, 0.25f, ObstacleMaterial.Wood) > 300f && After(nine, 360f, 0.25f, ObstacleMaterial.Wood) == 0f, "25 cm of pine");
            Assert(After(ak, 880f, 0.25f, ObstacleMaterial.Brick) == 0f && After(lps, 828f, 0.12f, ObstacleMaterial.Brick) > 200f, "Brick");
            Assert(After(lps, 828f, 0.15f, ObstacleMaterial.Concrete) == 0f && After(fifty, 887f, 0.10f, ObstacleMaterial.Concrete) > 200f, "Concrete");
            Assert(After(lps, 828f, 0.40f, ObstacleMaterial.EarthSandbag) == 0f, "A sandbag wall stops rifles");
            Assert(After(ak, 880f, 1.0f, ObstacleMaterial.SheetMetal) > 700f && After(ak, 880f, 0.05f, ObstacleMaterial.SteelArmor) == 0f,
                "A car body is two thin skins, armour is not");
            Assert(After(ak, 500f, 0.12f, ObstacleMaterial.Wood) < After(ak, 880f, 0.12f, ObstacleMaterial.Wood), "Range matters");
            Assert(After(ap, 890f, 0.012f, ObstacleMaterial.SteelArmor) > 200f && After(ak, 880f, 0.012f, ObstacleMaterial.SteelArmor) == 0f, "AP core");

            SimVec3 At(float deg) => new SimVec3((float)Math.Cos(deg * 0.0174533), -(float)Math.Sin(deg * 0.0174533), 0f);
            int Bounces(BulletSpec b, float deg, ObstacleMaterial mat)
            {
                int n = 0;
                for (int i = 0; i < 100; i++)
                {
                    var r = BulletSpecModel.EvaluateBarrier(b, At(deg), SimVec3.Up, 700f, 0.4f, mat, false, i / 100f, (i * 37 % 100) / 100f, new SimVec3(0.3f, 0.1f, -0.2f));
                    if (!r.Ricocheted) continue;
                    n++;
                    Assert(r.ExitDirection.Y > 0f && r.ExitSpeed < 700f && r.Tumbling, "A ricochet leaves the surface, slower and tumbling");
                }
                return n;
            }
            Assert(Bounces(lps, 4f, ObstacleMaterial.Concrete) > 80 && Bounces(lps, 45f, ObstacleMaterial.Concrete) == 0, "Critical angle");
            Assert(Bounces(ap, 18f, ObstacleMaterial.SteelArmor) > Bounces(ap, 18f, ObstacleMaterial.Wood), "Hardness");
        }

        private static void TestRealArmorAndTissue()
        {
            ArmorEvalResult Plate(string key, float v, int prior, float u)
            {
                BulletSpec b = BulletSpecModel.Get(key);
                return BulletSpecModel.EvaluateArmor(b, v, false, true, prior, BallisticsModel.EnergyOf(b.MassKg, v), 1f, u);
            }
            Assert(Plate("545_7n6", 880f, 0, 0.5f).Outcome == ArmorOutcome.StoppedByPlate
                && Plate("545_7n22", 890f, 0, 0.5f).Outcome == ArmorOutcome.PenetratedPlate, "AP must beat a plate that stops ball");
            Assert(Plate("545_7n22", 480f, 0, 0.5f).Outcome == ArmorOutcome.StoppedByPlate, "AP slows down and fails at range");
            Assert(Plate("9x19_fmj", 360f, 3, 0f).Outcome == ArmorOutcome.StoppedByPlate, "Pistol ball never holes a rifle plate");
            Assert(Plate("762x54_lps", 820f, 0, 0.5f).Outcome == ArmorOutcome.StoppedByPlate
                && Plate("762x54_lps", 820f, 2, 0.5f).Outcome == ArmorOutcome.PenetratedPlate, "A cracked plate gives way");
            Assert(Plate("50bmg_m33", 850f, 0, 0.99f).Outcome == ArmorOutcome.PenetratedPlate, ".50 BMG");

            float P(string key) { BulletSpec b = BulletSpecModel.Get(key); return BulletSpecModel.TissuePower(b, b.RefVelocityMs, false, false); }
            float chest = AnatomyTissueModel.ForRegionBase(AnatomicalRegion.Chest).PenetrationCost;
            Assert(P("9x19_fmj") > chest + BallisticPenetrationModel.MinExitPower, "9 mm ball goes through a soft chest");
            Assert(P("762x39_ps") > P("556_m855") && P("50bmg_m33") > P("762x54_lps"), "Depth order");
            var hp = BulletSpecModel.Resolve("9×19 mm", 0.008f, AmmoVariantKind.HP);
            Assert(BulletSpecModel.TissuePower(hp, 360f, false, false) < P("9x19_fmj")
                && BulletSpecModel.WoundFactor(hp, 360f, false) > BulletSpecModel.WoundFactor(BulletSpecModel.Get("9x19_fmj"), 360f, false), "Hollow point");
            var m855 = BulletSpecModel.Get("556_m855");
            Assert(BulletSpecModel.WoundFactor(m855, 900f, false) > BulletSpecModel.WoundFactor(m855, 600f, false), "Fragmentation needs speed");

            bool close = BulletAcousticModel.TryShockWave(880f, 0.0057f, 2f, out var near), distant = BulletAcousticModel.TryShockWave(880f, 0.0057f, 20f, out var far);
            Assert(close && distant && !BulletAcousticModel.TryShockWave(300f, 0.009f, 2f, out _), "Only supersonic bullets crack");
            Assert(near.PeakPa > far.PeakPa * 4f && far.DurationSec > near.DurationSec && far.DelaySec > near.DelaySec && near.Level01 > far.Level01,
                "Shock wave decays, stretches and arrives later with distance");
            Assert(near.DurationSec > 5e-5f && near.DurationSec < 5e-4f, $"N-wave of a rifle bullet lasts a fraction of a millisecond: {near.DurationSec}");
            Assert(BulletAcousticModel.DopplerPitch(-150f) > 1.5f && BulletAcousticModel.DopplerPitch(300f) < 0.6f, "Doppler");
        }
    }
}
