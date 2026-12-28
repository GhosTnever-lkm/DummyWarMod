using DummyWarMod.Simulation;

namespace DummyWarMod.Tests
{
    internal static partial class Program
    {
        private static void TestFiringRangeLifecycle()
        {
            foreach (bool originalAmmo in new[] { false, true })
            foreach (bool originalAi in new[] { false, true })
            {
                var range = new FiringRangeSession();
                bool ammo = originalAmmo, ai = originalAi;
                range.Request();
                Assert(range.ReplaceScene(true, ref ammo, ref ai), "Requested range scene must schedule setup once");
                Assert(ammo == originalAmmo && ai == originalAi, "A failed or delayed spawn must not change options");

                range.Enter(ref ammo, ref ai);
                Assert(ammo && ai, "Range operator must start with range options");
                // F7 changes made during the range apply locally, not to the next battle.
                ammo = false;
                ai = false;
                range.Request();
                Assert(range.ReplaceScene(true, ref ammo, ref ai), "Relaunch from inside the range must work");
                Assert(ammo == originalAmmo && ai == originalAi, "Relaunch must restore the first baseline");
                range.Enter(ref ammo, ref ai);
                Assert(!range.ReplaceScene(true, ref ammo, ref ai), "Same-name battle restart must not reopen the range");
                Assert(ammo == originalAmmo && ai == originalAi, "All combinations of pre-range settings must survive");

                ammo = !originalAmmo;
                ai = !originalAi;
                range.Reset(ref ammo, ref ai);
                Assert(ammo == !originalAmmo && ai == !originalAi, "An unrelated exit cannot undo later F7 choices");
                range.Request();
                Assert(!range.ReplaceScene(false, ref ammo, ref ai), "Menu or unrelated map must cancel the request");
                Assert(!range.ReplaceScene(true, ref ammo, ref ai), "Cancelled request cannot arm a later battle");

                range.Request();
                range.ReplaceScene(true, ref ammo, ref ai);
                range.Enter(ref ammo, ref ai);
                range.Reset(ref ammo, ref ai);
                Assert(ammo == !originalAmmo && ai == !originalAi, "Owner teardown must restore options");
            }
        }
    }
}
