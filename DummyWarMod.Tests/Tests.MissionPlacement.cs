using System.Collections;
using DummyWarMod.Simulation;

namespace DummyWarMod.Tests
{
    internal static partial class Program
    {
        private static void TestMissionPlacementLifecycle()
        {
            var placement = new MissionPlacement();
            Assert(!placement.TryStartCombat(), "An idle director cannot start combat");

            // A replaced Unity scene never retains old mission state. Only a queued custom map
            // survives the loading-screen / battle transition, and additive loads are unrelated.
            Assert(MissionPlacement.SceneChange(true, "CombatZone") == MissionSceneChange.ResetKeepPending,
                "Single CombatZone reload must reset even if no arena callback will follow");
            Assert(MissionPlacement.SceneChange(true, "Loading") == MissionSceneChange.ResetKeepPending,
                "A loading scene resets the old mission but retains the queued custom definition");
            Assert(MissionPlacement.SceneChange(true, "MainMenu") == MissionSceneChange.ResetClearPending,
                "Entering the menu abandons any pending destination");
            Assert(MissionPlacement.SceneChange(true, "EasternBattle") == MissionSceneChange.ResetClearPending,
                "Entering a different map abandons the queued custom destination");
            Assert(MissionPlacement.SceneChange(false, "MainMenu") == MissionSceneChange.Ignore &&
                MissionPlacement.SceneChange(false, "CombatZone") == MissionSceneChange.Ignore,
                "Additive loads must not reset, retreat from, or replace the current mission");

            // Simulate start, quick reset, F2 in ClearField, F2 during spawn, ready, then a real start.
            int first = placement.Begin();
            placement.Ready(first);
            int reset = placement.Begin();
            int effects = 0;
            IEnumerator Frames()
            {
                effects++;
                yield return null;
                effects++;
            }
            IEnumerator Setup()
            {
                yield return Frames();
                yield return Frames();
                placement.Ready(reset);
            }
            IEnumerator setup = placement.Guard(reset, Setup());
            Assert(setup.MoveNext(), "Cleanup began");
            var cleanup = (IEnumerator)setup.Current;
            Assert(cleanup.MoveNext() && !placement.TryStartCombat(), "F2 during cleanup must not start a battle");
            Assert(!cleanup.MoveNext() && setup.MoveNext(), "Cleanup finished and spawn began");
            var spawn = (IEnumerator)setup.Current;
            Assert(spawn.MoveNext() && !placement.TryStartCombat(), "F2 during staggered spawn must be ignored");
            Assert(!spawn.MoveNext() && !setup.MoveNext() && effects == 4, "All current placement steps completed");
            Assert(placement.TryStartCombat() && placement.InCombat, "Normal start still works once ready");
            Assert(!placement.TryStartCombat(), "A duplicate start must not restart the battle clock");

            // Stop or replace a mission while both the parent and a nested placement step are suspended.
            foreach (bool replace in new[] { false, true })
            {
                effects = 0;
                reset = placement.Begin();
                setup = placement.Guard(reset, Setup());
                Assert(setup.MoveNext(), "Old setup started");
                cleanup = (IEnumerator)setup.Current;
                Assert(cleanup.MoveNext() && effects == 1, "Old cleanup suspended");
                placement.Cancel();
                int replacement = replace ? placement.Begin() : 0;
                Assert(!cleanup.MoveNext() && !setup.MoveNext() && effects == 1,
                    "Neither stale cleanup nor its caller may touch the replacement field");
                placement.Ready(reset);
                Assert(!placement.TryStartCombat(), "Obsolete completion cannot unlock the replacement or stopped mission");
                if (replace)
                {
                    placement.Ready(replacement);
                    Assert(placement.TryStartCombat(), "Replacement can start normally");
                }
            }
        }
    }
}
