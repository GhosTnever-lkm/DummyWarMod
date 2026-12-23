using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using DummyWarMod.Simulation;

namespace DummyWarMod.Tests
{
    internal static partial class Program
    {
        private static void ArsenalPass()
        {
            // In the installed AKS-74U the old 68% clamp landed on the magazine.
            var shortAk = new WeaponForeendModel("aks74u", -0.263f, 0.730f, -0.011f, 0.070f, 0.260f);
            Assert(shortAk.Z > 0.27f && shortAk.Z < 0.32f, "AKS hand must clear the magazine");
            shortAk.Edge(-0.011f, -0.070f, 0.18f, -0.011f, -0.050f, 0.25f);
            shortAk.Edge(0.040f, -0.050f, 0.20f, 0.040f, -0.050f, 0.37f);
            Assert(shortAk.SupportY(0.035f) == 0.035f, "Outboard or non-crossing edges moved hand");
            shortAk.Edge(-0.010f, 0.035f, 0.25f, -0.010f, 0.045f, 0.35f);
            Assert(Math.Abs(shortAk.SupportY(0f) - 0.044f) < 0.001f, "Interpolate the underside of sparse panels");
            var val = new WeaponForeendModel("asval", -0.292f, 0.860f, -0.009f, 0.114f, 0.240f);
            val.Edge(0f, 0.081f, 0.30f, 0f, 0.081f, 0.20f);
            Assert(Math.Abs(val.SupportY(0.028f) - 0.085f) < 0.001f, "VAL hand floats below fore-end");
            val.Edge(0f, -0.080f, 0.20f, 0f, -0.080f, 0.30f);
            Assert(val.SupportY(0.028f) == 0.028f, "Do not snap down onto vertical furniture");

            // Unity types aren't linked into this test executable. Check catalog/mesh routing at source.
            string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "DummyWarMod", "Weapons"));
            string registry = File.ReadAllText(Path.Combine(root, "CustomWeaponRegistry.cs"));
            string builder = File.ReadAllText(Path.Combine(root, "CustomWeaponMeshBuilder.cs"));
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match match in Regex.Matches(registry, "\\bId\\s*=\\s*\"([^\"]+)\""))
            {
                string id = match.Groups[1].Value;
                Assert(ids.Add(id), "Duplicate custom ID: " + id);
                Assert(builder.Contains("case \"" + id + "\":"), "No procedural model for " + id);
            }
            Assert(ids.Count >= 26 && ids.Contains("x95") && ids.Contains("m110"), "Missing arsenal expansion");
        }
    }
}
