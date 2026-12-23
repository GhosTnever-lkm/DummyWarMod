using System;
using DummyWarMod.Simulation;

namespace DummyWarMod.Tests
{
    internal static partial class Program
    {
        private static void TestOpticWindows()
        {
            // Reference centres from triangle cross sections, not the attachment anchor.
            foreach (var sample in new[] { (true, 0.088f, 0.033166f), (false, 0.088f, 0.025637f),
                (true, 0.210f, 0.033067f), (false, 0.210f, 0.026331f) })
            {
                float center = ReflexWindow.CenterHeight(sample.Item1, sample.Item2);
                Assert(Math.Abs(center - sample.Item3) < 0.000025f, "Projected aperture center");
            }
            foreach (int grip in new[] { 1, 3, 4, 5 })
            {
                var input = new OperatorProfile { PrimaryWeaponId = "x95", Optic = 13, Grip = grip };
                var output = new OperatorProfile();
                string code = OperatorLoadoutModel.EncodeBuildCode(input);
                Assert(OperatorLoadoutModel.TryApplyBuildCode(code, output) && output.Grip == grip && output.Optic == 13,
                    "Halo and lower rail must survive build code import");
                Assert(OperatorLoadoutModel.GetAttachmentPriceRub(2, grip) > 0, "Grip price");
            }
        }
    }
}
