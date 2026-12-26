using System;
using System.IO;
using DummyWarMod.Simulation;

namespace DummyWarMod.Tests
{
    internal static partial class Program
    {
        private static void TestHitMomentumVector()
        {
            var incoming = SimVec3.Forward;
            var outgoing = new SimVec3(0.6f, 0f, 0.8f);
            SimVec3 p = BulletSpecModel.DeliveredMomentumVectorNs(0.008f, 800f, incoming, 600f, outgoing);
            Assert(Math.Abs(p.X + 2.88f) < 0.0001f && Math.Abs(p.Z - 2.56f) < 0.0001f,
                "Deflection must push opposite the outgoing transverse momentum, not just along the shot");
            SimVec3 conserved = p + outgoing * (0.008f * 600f);
            Assert((conserved - incoming * 6.4f).Magnitude < 0.0001f, "Vector momentum must balance");
            Assert(Math.Abs(BulletSpecModel.DeliveredMomentumNs(0.008f, 800f, incoming, 600f, outgoing) - p.Magnitude) < 0.0001f,
                "Legacy magnitude helper uses the same conserved vector");
            var stop = BulletSpecModel.DeliveredMomentumVectorNs(0.008f, 800f, incoming, 0f, outgoing);
            var pass = BulletSpecModel.DeliveredMomentumVectorNs(0.008f, 800f, incoming, 790f, incoming);
            Assert(Math.Abs(stop.Z - 6.4f) < 0.0001f && pass.Magnitude < 0.081f, "Stops vs pass-through");
            var bounce = BulletSpecModel.DeliveredMomentumVectorNs(0.008f, 800f, incoming, 600f, -incoming);
            Assert(Math.Abs(bounce.Z - 11.2f) < 0.0001f, "Ricochets transfer reversed momentum too");
        }

        private static void TestHitMomentumInvalidInputs()
        {
            SimVec3 unit = SimVec3.Forward;
            var normalized = BulletSpecModel.DeliveredMomentumVectorNs(0.008f, 800f, unit * 9f, 600f, unit * 2f);
            Assert(Math.Abs(normalized.Z - 1.6f) < 0.0001f, "Non-unit directions cannot multiply impulse");
            var invalid = BulletSpecModel.DeliveredMomentumVectorNs(float.NaN, float.PositiveInfinity, unit, -50f, unit);
            Assert(invalid.SqrMagnitude == 0f, "Invalid mass/speed cannot enter PhysX");
            var excess = BulletSpecModel.DeliveredMomentumVectorNs(0.008f, 100f, unit, 900f, unit);
            Assert(excess.Magnitude == 0f, "An erroneous faster exit cannot create reverse momentum");
            var missing = BulletSpecModel.DeliveredMomentumVectorNs(0.008f, 800f,
                new SimVec3(float.NaN, 0f, 0f), 0f, unit);
            Assert(missing.SqrMagnitude == 0f, "Invalid direction is finite zero");
        }

        private static void TestHitCalibreAndRegionReflex()
        {
            var chest = BallisticHitReactionModel.EvaluateImpactAndFlinch(AnatomicalRegion.Chest, 2f, 2f, 1f, true, true);
            var pistol = BallisticHitReactionModel.WithDeliveredMomentum(chest, 2.8f);
            var rifle = BallisticHitReactionModel.WithDeliveredMomentum(chest, 6.4f);
            Assert(pistol.FlinchTargetAngleDeg < rifle.FlinchTargetAngleDeg, "Calibre momentum differentiates visible reflex");
            Assert(pistol.LinearImpulseNs == 2.8f && rifle.LinearImpulseNs == 6.4f, "No artistic physical impulse multiplier");
            Assert(rifle.TorqueImpulseNm == 0f, "AddForceAtPosition already supplies torque; no extra spin");
            var zero = BallisticHitReactionModel.WithDeliveredMomentum(chest, 0f);
            Assert(!zero.ApplyLocalFlinch && zero.FlinchTargetAngleDeg == 0f, "Zero momentum does not invent a jerk");
            foreach (AnatomicalRegion region in Enum.GetValues(typeof(AnatomicalRegion)))
            {
                var live = BallisticHitReactionModel.EvaluateImpactAndFlinch(region, 10f, 10f, 1.85f, true, true);
                live = BallisticHitReactionModel.WithDeliveredMomentum(live, 40f);
                Assert(live.FlinchTargetAngleDeg <= BallisticHitReactionModel.GetFlinchAngleLimitDeg(region), "Anatomical cap");
                var dead = BallisticHitReactionModel.EvaluateImpactAndFlinch(region, 10f, 10f, 1f, true, false);
                dead = BallisticHitReactionModel.WithDeliveredMomentum(dead, 40f);
                Assert(!dead.ApplyLocalFlinch && dead.LinearImpulseNs == 40f, "Ragdolls get momentum, not living reflex");
            }
        }

        private static void TestHitArmourReflex()
        {
            var plate = BallisticHitReactionModel.EvaluateImpactAndFlinch(AnatomicalRegion.Chest,
                2f, 2f, 1f, true, true, ArmorOutcome.StoppedByPlate, 50f);
            var helmet = BallisticHitReactionModel.EvaluateImpactAndFlinch(AnatomicalRegion.Head,
                2f, 2f, 1f, true, true, ArmorOutcome.DeflectedByHelmet, 20f);
            plate = BallisticHitReactionModel.WithDeliveredMomentum(plate, 5f);
            helmet = BallisticHitReactionModel.WithDeliveredMomentum(helmet, 5f);
            Assert(plate.LinearImpulseNs == 5f && helmet.LinearImpulseNs == 5f, "Armour never multiplies bullet momentum");
            Assert(plate.ApplyLocalFlinch && helmet.ApplyLocalFlinch, "Armour retains blunt reflex");
            Assert(plate.FlinchTargetAngleDeg <= 14f && helmet.FlinchTargetAngleDeg <= 18f, "Armour regional caps");
        }

        private static void TestHitMaterialVfxBudget()
        {
            int[] oldCounts = { 5, 7, 7, 8, 6, 7, 7, 8 };
            foreach (ObstacleMaterial material in Enum.GetValues(typeof(ObstacleMaterial)))
            {
                var near = ImpactPresentationModel.Evaluate(material, 5f, 1f);
                var mid = ImpactPresentationModel.Evaluate(material, 40f, 1f);
                var far = ImpactPresentationModel.Evaluate(material, 90f, 1f);
                var off = ImpactPresentationModel.Evaluate(material, 5f, 0f);
                Assert(near.ParticleCount <= oldCounts[(int)material], "Near particle ceiling never exceeds baseline");
                Assert(far.ParticleCount <= mid.ParticleCount && mid.ParticleCount <= near.ParticleCount, "Distance only subtracts detail");
                Assert(far.LifeScale < near.LifeScale, "Distant particles die sooner, not larger");
                Assert(off.ParticleCount == 0 && !off.Flare, "Governor zero is really off");
                Assert(ImpactPresentationModel.Evaluate(material, float.NaN, float.NaN).ParticleCount == 0, "Invalid budget is off");
                Assert(!far.Flare, "No far vehicle flare");
            }
            var brick = ImpactPresentationModel.Evaluate(ObstacleMaterial.Brick, 5f, 1f);
            var plaster = ImpactPresentationModel.Evaluate(ObstacleMaterial.PlasterDrywall, 5f, 1f);
            var concrete = ImpactPresentationModel.Evaluate(ObstacleMaterial.Concrete, 5f, 1f);
            Assert(brick.DustTint.X > brick.DustTint.Y * 1.5f && plaster.DustTint.X > concrete.DustTint.X,
                "Brick is warm, plaster pale, concrete grey; not three identical impacts");
            var steel = ImpactPresentationModel.Evaluate(ObstacleMaterial.SteelArmor, 5f, 1f);
            var sheet = ImpactPresentationModel.Evaluate(ObstacleMaterial.SheetMetal, 5f, 1f);
            Assert(steel.SparkCount > sheet.SparkCount && steel.Flare && !sheet.Flare, "Armour differs from thin vehicle panels");
        }

        private static void TestHitSurfaceOwnership()
        {
            Assert(!ImpactPresentationModel.ShouldEmitSurface(true) && ImpactPresentationModel.ShouldEmitSurface(false),
                "Flesh keeps the existing blood/body effect, not concrete chips");
            Assert(ImpactPresentationModel.ResolveVehicleFallback(ObstacleMaterial.Concrete, true) == ObstacleMaterial.SheetMetal,
                "Unnamed light hull uses sheet metal rather than masonry");
            Assert(ImpactPresentationModel.ResolveVehicleFallback(ObstacleMaterial.Concrete, true, true) == ObstacleMaterial.SteelArmor,
                "Unnamed heavy armored hull uses steel armor sparks and near flare");
            Assert(ImpactPresentationModel.ResolveVehicleFallback(ObstacleMaterial.Concrete, true, false) == ObstacleMaterial.SheetMetal,
                "Unnamed light vehicle hull uses sheet metal");
            Assert(ImpactPresentationModel.ResolveVehicleFallback(ObstacleMaterial.Glass, true, true) == ObstacleMaterial.Glass,
                "Glass on vehicles stays glass");
            Assert(ImpactPresentationModel.ResolveVehicleFallback(ObstacleMaterial.Concrete, false) == ObstacleMaterial.Concrete,
                "Ordinary walls stay concrete");
        }

        private static void TestHitRuntimeWiring()
        {
            // Unlike legacy asset audits, explicitly inspect this worktree, never ../src.
            string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "DummyWarMod"));
            string pipeline = File.ReadAllText(Path.Combine(root, "Tactics", "Ballistics", "BallisticPenetrationPipeline.cs"));
            string flinch = File.ReadAllText(Path.Combine(root, "Tactics", "Ballistics", "LocalFlinchController.cs"));
            string vfx = File.ReadAllText(Path.Combine(root, "Tactics", "BallisticsVfxSystem.cs"));
            Assert(pipeline.Split("ApplyMomentumImpactAndFlinch(").Length - 1 == 3,
                "Stops, ricochets and tissue exits must all use conserved vector momentum");
            Assert(flinch.Contains("BallisticHitReactionModel.WithDeliveredMomentum")
                && flinch.Contains("slots[i].ReturnDamping = imp.ReturnDamping"), "Runtime uses tested model and refreshes spring");
            Assert(vfx.Contains("ImpactPresentationModel.ShouldEmitSurface")
                && vfx.Contains("ImpactPresentationModel.ResolveVehicleFallback")
                && vfx.Contains("ImpactPresentationModel.Evaluate(mat, Mathf.Sqrt(distSq), vfxBudget.ParticleCountScale01)"),
                "Runtime uses tested flesh/vehicle/material/governor decisions");
            Assert(!vfx.Contains("new GameObject(") && !vfx.Contains("new Material("),
                "Material impacts reuse existing pooled renderers and materials");
        }
    }
}
