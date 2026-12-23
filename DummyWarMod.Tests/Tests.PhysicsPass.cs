using System;
using DummyWarMod.Simulation;

namespace DummyWarMod.Tests
{
    internal static partial class Program
    {
        private static void TestPhysicsBlastExposure()
        {
            float open = FragmentationModel.SampleCover(false, false, false);
            float partial = FragmentationModel.SampleCover(true, false, false);
            float wall = FragmentationModel.SampleCover(true, true, true);
            Assert(open == 0f && partial > open && partial < wall && wall == 1f, "Pose samples must distinguish partial cover");
            float[] targets = { 2f, 0f, 0f, open, 2f, 0f, 0f, partial, 2f, 0f, 0f, wall,
                                6f, 0f, 0f, open, 11f, 0f, 0f, open, 14f, 0f, 0f, open };
            float[] frag = new float[6], pressure = new float[6];
            NativeRustBridge.BatchFragmentationEval(0f, 0f, 0f, 10f, 6f, 1f, targets, 6, frag, pressure);
            Assert(frag[0] > frag[1] && frag[1] > frag[2] && pressure[0] > pressure[1] && pressure[1] > pressure[2],
                "Partial cover must attenuate both channels less than a wall");
            Assert(frag[2] / frag[0] < pressure[2] / pressure[0] && pressure[2] > 0f, "Wall must block fragments more strongly");
            Assert(frag[3] < frag[0] && pressure[3] < pressure[0] && frag[4] == 0f && pressure[4] > 0f && pressure[5] == 0f,
                "Pressure must extend beyond the fragment radius then stop");
            var hit = FragmentationModel.ResolveBatchHit(frag[1], pressure[1], 2f, partial, 1f, 0, false, out _);
            var plated = FragmentationModel.ResolveBatchHit(frag[1], pressure[1], 2f, partial, 1f, 0, true, out _);
            Assert(Math.Abs(hit.FragDamage - frag[1]) < 0.001f && plated.FragDamage < hit.FragDamage
                && plated.Overpressure01 == hit.Overpressure01, "Do not attenuate twice or apply armor to pressure");
        }

        private static void TestPhysicsBarrierBudget()
        {
            SimVec3 grazing = new SimVec3(1f, -0.10f, 0f).Normalized();
            PenetrationResult Impact(SimVec3 dir, float speed, ObstacleMaterial mat, float roll) =>
                BallisticsModel.EvaluateObstacleImpact(dir, SimVec3.Up, speed, 0.004f, 0.12f, mat, false, roll, SimVec3.Zero);
            var direct = Impact(-SimVec3.Up, 800f, ObstacleMaterial.Wood, 1f);
            var slant = Impact(grazing, 800f, ObstacleMaterial.Wood, 1f);
            var hard = Impact(grazing, 800f, ObstacleMaterial.Concrete, 0.15f);
            var spent = Impact(grazing, 180f, ObstacleMaterial.Concrete, 0.15f);
            Assert(direct.Penetrated && slant.Penetrated && slant.ResidualEnergy < direct.ResidualEnergy
                && slant.EffectiveThickness == direct.EffectiveThickness, "Do not apply obliquity twice to a measured chord");
            Assert(hard.Ricocheted && hard.ExitDirection.Y > 0f && hard.ExitSpeed < 800f && !spent.Ricocheted && !spent.Penetrated,
                "Only the energetic grazing strike should rebound");
            var plate = BallisticPenetrationModel.EvaluateBarrierPenetrationAndRicochet(1.5f, 600f, 0.025f, 8.5f, 0.88f, 1f, 0f);
            var next = BallisticPenetrationModel.EvaluateBarrierPenetrationAndRicochet(plate.ResidualEnergy, plate.ResidualSpeedMps,
                0.025f, 8.5f, 0.88f, 1f, 0f);
            Assert(plate.Penetrated && !next.Penetrated && Math.Abs(plate.EnergyLost + next.EnergyLost - 1.5f) < 0.001f,
                "A second barrier must consume only the remaining energy");
            var slow = BallisticPenetrationModel.EvaluateBarrierPenetrationAndRicochet(0.3f, 100f, 0.025f, 8.5f, 0.88f, 0.1f, 0f);
            Assert(!slow.Ricocheted && slow.ResidualEnergy == 0f, "A slow round must stop even at the lowest ricochet roll");
        }
    }
}
