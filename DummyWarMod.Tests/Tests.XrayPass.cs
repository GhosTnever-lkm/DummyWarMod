using DummyWarMod.Simulation;

namespace DummyWarMod.Tests
{
    internal static partial class Program
    {
        private static void TestXrayTissuePath()
        {
            var front = new SimVec3(-0.10f, 0.035f, 0.15f);
            var back = new SimVec3(-0.10f, 0.035f, -0.15f);
            var shallow = AnatomyTissueModel.TracePath(AnatomicalRegion.Chest, front, back, -1, 0.35f);
            Assert(shallow.Stopped && shallow.Contacts == BoneFractureFlags.RibCageSternum
                && shallow.Fractures == 0 && shallow.Organs == 0, "Stopped round must not damage deeper tissues");
            var deep = AnatomyTissueModel.TracePath(AnatomicalRegion.Chest, front, back, -1, 5f);
            Assert(!deep.Stopped && !deep.OrganFirst && deep.FirstBone == BoneFractureFlags.RibCageSternum
                && deep.FirstOrgan == AnatomicalOrgan.LeftLung, "Front chest path must reflect actual intersections");
            var soldier = new AnatomyModel();
            soldier.ApplyPath(in deep, 5f);
            var state = soldier.GetSnapshot();
            Assert(state.LungDamaged && state.ExtraInternalBleedRate > 0f && state.MoveSpeedMult < 1f,
                "The same wound must drive breathing, bleeding and movement");
            var invalid = AnatomyTissueModel.TracePath(AnatomicalRegion.Chest, front, back, -1, float.NaN);
            soldier.ApplyPath(in invalid, float.NaN);
            Assert(soldier.PathCount == 1 && soldier.LastPath.Organs == deep.Organs, "Invalid samples cannot overwrite a real path");
        }

        private static void TestXrayGripAndRecovery()
        {
            var soldier = new AnatomyModel();
            var graze = AnatomyTissueModel.TracePath(AnatomicalRegion.Forearm,
                new SimVec3(0.04f, 0f, 0.04f), new SimVec3(0.04f, 0f, -0.04f), 1, 1f);
            soldier.ApplyPath(in graze, 1f);
            Assert(graze.Organs == 0 && graze.Contacts == 0 && soldier.GetSnapshot().AimSwayMult > 1f,
                "Even without a fracture, forearm trauma temporarily affects grip");
            soldier.Step(10f);
            Assert(soldier.GetSnapshot().AimSwayMult == 1f, "Grip should recover after a graze");
            var through = AnatomyTissueModel.TracePath(AnatomicalRegion.Forearm,
                new SimVec3(0f, 0f, 0.07f), new SimVec3(0f, 0f, -0.07f), 1, 3f);
            soldier.ApplyPath(in through, 3f);
            soldier.Step(10f);
            Assert(through.OrganFirst && through.FirstOrgan == AnatomicalOrgan.RadialArtery && soldier.PathCount == 2
                && soldier.GetSnapshot().RightArmBroken && soldier.GetSnapshot().AimSwayMult > 1f,
                "A vessel followed by a fracture produces lasting effects on the correct arm");
            soldier.Reset();
            Assert(soldier.PathCount == 0 && soldier.GetSnapshot().AimSwayMult == 1f, "Reset must clear wounds and track");
        }
    }
}
