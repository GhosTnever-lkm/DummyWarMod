using System;

namespace DummyWarMod.Simulation
{
    /// <summary>
    /// Shared, side-effect-free detection of an explicitly requested automatic TestLab run.
    /// Scenario validity is deliberately not considered here: malformed explicit requests
    /// must also use the transient configuration and then fail through the normal validator.
    /// </summary>
    public static class TestLabCliMode
    {
        public static bool IsRunFlag(string arg) =>
            string.Equals(arg, "--test-lab", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(arg, "--test", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(arg, "-testlab", StringComparison.OrdinalIgnoreCase);

        public static bool IsScenarioArgument(string arg) =>
            arg != null && arg.StartsWith("--scenario=", StringComparison.OrdinalIgnoreCase);

        public static bool IsAutoRunRequested(string[] args)
        {
            if (args == null) return false;
            foreach (string arg in args)
                if (IsRunFlag(arg) || IsScenarioArgument(arg)) return true;
            return false;
        }
    }
}
