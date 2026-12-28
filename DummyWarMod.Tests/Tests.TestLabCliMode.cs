using DummyWarMod.Simulation;

namespace DummyWarMod.Tests
{
    internal static partial class Program
    {
        private static void TestTestLabCliModeIsolation()
        {
            Assert(!TestLabCliMode.IsAutoRunRequested(null), "Null command line does not select TestLab");
            Assert(!TestLabCliMode.IsAutoRunRequested(new string[0]), "Empty command line keeps ordinary configuration");
            Assert(!TestLabCliMode.IsAutoRunRequested(new[] { "DummyWar.exe", "-batchmode", "-nographics", "--headless", "--screenshots", "--output=fixture", "--test-run-id=fixture", "--seed=1" }),
                "Headless and auxiliary flags alone must not select TestLab");
            foreach (string flag in new[] { "--test-lab", "--test", "-testlab", "--TEST-LAB", "--TEST", "-TESTLAB" })
                Assert(TestLabCliMode.IsAutoRunRequested(new[] { "DummyWar.exe", flag }), "Explicit TestLab flag selects isolation: " + flag);
            foreach (string flag in new[] { "--scenario=smoke", "--SCENARIO=all", "--scenario=", "--scenario=unknown_fixture", "--scenario=one,,two", "--scenario=   " })
                Assert(TestLabCliMode.IsAutoRunRequested(new[] { "DummyWar.exe", flag }), "Explicit scenario request, including invalid text, selects isolation");
            foreach (string flag in new[] { "--test-lab-extra", "--test=", "--scenario", "--scenarioX=fixture", " --test", "--test ", "file--test", null, "" })
                Assert(!TestLabCliMode.IsAutoRunRequested(new[] { "DummyWar.exe", flag }), "Near-match must not silently select TestLab");
            Assert(TestLabCliMode.IsAutoRunRequested(new[] { "DummyWar.exe", null, "-batchmode", "--scenario=unknown_fixture", "--test-lab" }),
                "Mixed explicit invalid request remains isolated before validation");
            Assert(TestLabCliMode.IsScenarioArgument("--SCENARIO=") && !TestLabCliMode.IsScenarioArgument("--scenario"),
                "Scenario-argument parsing uses the same exact prefix as mode detection");
            Assert(TestLabCliMode.IsRunFlag("--TEST") && !TestLabCliMode.IsRunFlag("--test-run-id=fixture"),
                "Run-flag parsing and early detection agree");
        }
    }
}
