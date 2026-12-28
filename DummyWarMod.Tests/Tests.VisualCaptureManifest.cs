using System;
using DummyWarMod.Simulation;

namespace DummyWarMod.Tests
{
    internal static partial class Program
    {
        private static void TestVisualCaptureManifestContracts()
        {
            const string scenario = VisualCaptureManifestModel.Scenario;
            string[] solo = { scenario }, cli = { "dummy.exe", "--scenario=" + scenario };
            Assert(VisualCaptureManifestModel.Gate(solo, cli, false, true, false, true, false) == null, "Gallery accepts isolated dedicated CLI");
            Assert(VisualCaptureManifestModel.Gate(new[] { scenario, "smoke" }, cli, false, true, false, true, false) != null
                && VisualCaptureManifestModel.Gate(solo, new[] { "--scenario=smoke," + scenario }, false, true, false, true, false) != null
                && VisualCaptureManifestModel.Gate(solo, new[] { cli[1], cli[1] }, false, true, false, true, false) != null
                && VisualCaptureManifestModel.Gate(solo, cli, false, true, false, true, true) != null
                && VisualCaptureManifestModel.Gate(solo, cli, false, true, true, true, false) != null
                && VisualCaptureManifestModel.Gate(solo, Array.Empty<string>(), false, true, false, true, false) != null,
                "Mixed, duplicate, missing, headless, and occupied gallery sessions fail closed");
            Assert(VisualCaptureManifestModel.IsNeutralStartup("Boot") && VisualCaptureManifestModel.IsNeutralStartup("MainMenu")
                && !VisualCaptureManifestModel.IsNeutralStartup("LiveScene") && !VisualCaptureManifestModel.IsNeutralStartup(null),
                "Only verified neutral startup scenes may transition to the menu");
            var partial = new VisualCaptureManifestModel();
            Assert(partial.ExpectedCount == 57 && !partial.ChecksPass && !partial.CaptureComplete, "An empty run cannot pass");
            Assert(!partial.Begin("../man_v0_body_0.png") && partial.Begin("man_v0_body_0.png")
                && !partial.Begin("man_v0_body_0.png"), "Unexpected paths and duplicate frame keys rejected");
            partial.Finish("man_v0_body_0.png", false, false, null);
            Assert(partial.WrittenCount == 0 && partial.Missing().Contains("man_v0_body_0.png"), "Failed commit does not produce capture coverage");

            var complete = new VisualCaptureManifestModel();
            bool allUnique = true;
            foreach (string file in complete.ExpectedFiles)
            {
                allUnique &= complete.Begin(file);
                string digest = file.StartsWith("child_v0_", StringComparison.Ordinal) &&
                    (file.EndsWith("_head.png", StringComparison.Ordinal) || file.EndsWith("_open.png", StringComparison.Ordinal) || file.EndsWith("_reopen.png", StringComparison.Ordinal))
                    ? "rest-pixels" : file;
                complete.Finish(file, true, false, digest);
            }
            Assert(allUnique && complete.ChecksPass && complete.CaptureComplete && complete.WrittenCount == 57 && complete.UnexpectedMatches == 0
                && complete.Note("child_v0_blink_reopen.png").Contains("expected_rest_match"), "Full fixture passes; documented resting blink matches are not defects");
            string index = complete.HtmlIndex(-17, "A<B");
            Assert(index.Contains("A&lt;B") && index.Contains("elderly_v4_head.png") && !index.Contains("<script")
                && VisualCaptureManifestModel.ReviewStatus == "NOT_REVIEWED", "Offline index is escaped, local and never marks artwork approved");
            var suspect = new VisualCaptureManifestModel();
            foreach (string file in suspect.ExpectedFiles)
            {
                suspect.Begin(file);
                bool f = file == "man_v0_body_0.png";
                suspect.Finish(file, true, f, f || file == "man_v0_body_45.png" ? "same-pixels" : file);
            }
            Assert(suspect.CaptureComplete && !suspect.ChecksPass && suspect.FlatCount == 1 && suspect.UnexpectedMatches == 1,
                "Uniform and unexpectedly identical images are diagnosed separately from capture count");
            var failure = new VisualCaptureManifestModel();
            bool first = failure.TryPublish("manifest", () => throw new System.IO.IOException());
            bool second = failure.TryPublish("coverage", () => throw new UnauthorizedAccessException());
            Assert(!first && !second && !failure.ChecksPass && failure.Errors == 2 && failure.FirstError == "Could not publish manifest: IOException",
                "In-memory evidence survives multiple artifact writer failures");
        }
    }
}
