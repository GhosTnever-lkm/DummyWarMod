using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Civilians;
using DummyWarMod.Simulation;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DummyWarMod.TestLab
{
    public sealed partial class TestLabRunner
    {
        private const int NpcGalleryLayer = 30;
        private const int NpcGalleryWidth = 1280;
        private const int NpcGalleryHeight = 720;
        private static readonly Vector3 NpcGalleryOrigin = new Vector3(2200f, -430f, 2200f);

        // Explicit CLI visual audit only. No ordinary game scene, main camera, actor manager,
        // personal saves or gameplay setup is modified by this gallery.
        private const string NpcGalleryGap =
            "Actual runtime civilian actors: not covered (isolated peaceful runtime scene not verified). " +
            "Ordinary noncivil NPCs: not covered (peaceful runtime rendering path not verified). " +
            "Adult native animated eyes require registration and are not present in this render-only gallery. " +
            "Child staged blink images use the pure visual curve on cloned layers, not observed gameplay animation.\n";
        private const string NpcGalleryRig = "npc-studio-v1:32deg/near0.03/far24/3-point";

        private sealed class GalleryCaptureRun
        {
            internal readonly VisualCaptureManifestModel Ledger = new VisualCaptureManifestModel();
            internal string DirectoryPath, Manifest, Build;
            internal bool Finished, ArtifactFault;
            internal readonly StringBuilder Rows = new StringBuilder("file\tbuild\tutc\tcoverage\tkind\toutfit_variant\tcosmetic_seed\tpose\tangle_deg\telapsed_sec\twidth\theight\tstatus\tcamera_xyz\tcamera_quat_xyzw\tfov_deg\trig\tpng_sha256\tcontent_diagnostic\n");
            internal void Fault(string message)
            {
                Ledger.Fail(message);
                TestLabErrorListener.Record("NPC gallery: " + message, false);
            }
        }

        // Register exactly one pessimistic report before any I/O or scene transition.
        private IEnumerator RunNpcVisualGallery(bool interactive)
        {
            ActiveScenario = VisualCaptureManifestModel.Scenario;
            var report = new ScenarioReport { Scenario = ActiveScenario, Seed = TestLabConfig.Seed, MapScene = "render-only",
                Passed = false, FailReason = "NPC gallery did not complete." };
            completedReports.Add(report);
            TestLabErrorListener.Reset();
            var run = new GalleryCaptureRun();
            var steps = RunNpcGallerySteps(interactive, report, run);
            try
            {
                while (true)
                {
                    bool more;
                    try { more = steps.MoveNext(); }
                    catch (Exception ex) { run.Fault("Capture aborted: " + ex.GetType().Name); break; }
                    if (!more) break;
                    yield return steps.Current;
                }
            }
            finally
            {
                try { (steps as IDisposable)?.Dispose(); }
                catch (Exception ex) { run.Fault("Stage cleanup failed: " + ex.GetType().Name); }
                CompleteNpcGallery(run, report);
            }
        }

        private IEnumerator RunNpcGallerySteps(bool interactive, ScenarioReport report, GalleryCaptureRun run)
        {
            string scene = SceneManager.GetActiveScene().name;
            Plugin.Log?.LogInfo($"[NPC_GALLERY] Preconditions: interactive={interactive}, autorun={TestLabConfig.AutoRunEnabled}, headless={TestLabConfig.IsHeadless}, screenshots={TestLabConfig.CaptureScreenshots}, scene={scene}, loading={LoadingScreen.Busy}");
            string gate = VisualCaptureManifestModel.Gate(TestLabConfig.ScenarioQueue, Environment.GetCommandLineArgs(),
                interactive, TestLabConfig.AutoRunEnabled, TestLabConfig.IsHeadless || Application.isBatchMode,
                TestLabConfig.CaptureScreenshots, CombatBrain.All.Count != 0);
            if (gate != null) { run.Fault(gate + " No fallback."); yield break; }
            if (!VisualCaptureManifestModel.IsNeutralStartup(scene))
            { run.Fault("Not an isolated Boot/MainMenu start. No scene transition allowed."); yield break; }

            // Only the explicitly launched TestLab process may transition to its neutral MainMenu.
            // Use the same existing menu route as the field_ops_ui visual audit, never a battle scenario.
            float waitStart = Time.realtimeSinceStartup;
            while (LoadingScreen.Busy && Time.realtimeSinceStartup - waitStart < 15f) yield return null;
            if (!LoadingScreen.Busy && (SceneManager.GetActiveScene().name != "MainMenu" || FindFirstObjectByType<GameMenu>() == null))
            {
                if (CombatBrain.All.Count != 0 || !VisualCaptureManifestModel.IsNeutralStartup(SceneManager.GetActiveScene().name))
                { run.Fault("Occupied or non-neutral scene; no scene transition allowed."); yield break; }
                SceneFlow.ToMenu();
                waitStart = Time.realtimeSinceStartup;
                while ((SceneManager.GetActiveScene().name != "MainMenu" || LoadingScreen.Busy ||
                    FindFirstObjectByType<GameMenu>() == null) && Time.realtimeSinceStartup - waitStart < 15f)
                    yield return null;
            }
            for (int frame = 0; frame < 8; frame++) yield return null;
            bool menuReady = SceneManager.GetActiveScene().name == "MainMenu" && !LoadingScreen.Busy &&
                FindFirstObjectByType<GameMenu>() != null;
            bool anyGameplayActors = CombatBrain.All.Count != 0;
            Plugin.Log?.LogInfo($"[NPC_GALLERY] Scene gate: scene={SceneManager.GetActiveScene().name}, menuReady={menuReady}, gameplayActorsPresent={anyGameplayActors}");
            if (!menuReady || anyGameplayActors)
            {
                run.Fault($"Neutral MainMenu not proven: scene={SceneManager.GetActiveScene().name}, menuReady={menuReady}, gameplayActorsPresent={anyGameplayActors}. No fallback.");
                yield break;
            }

            run.DirectoryPath = Path.Combine(TestLabConfig.OutputDir, "npc_gallery_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(run.DirectoryPath);
            run.Manifest = Path.Combine(run.DirectoryPath, "manifest.tsv");
            run.Build = typeof(TestLabRunner).Assembly.GetName().Version.ToString() + "/" +
                typeof(TestLabRunner).Assembly.ManifestModule.ModuleVersionId.ToString("D");
            if (!TryWriteGalleryArtifact(run, run.Manifest, run.Rows.ToString(), "manifest header") ||
                !TryWriteGalleryArtifact(run, Path.Combine(run.DirectoryPath, "coverage.txt"),
                    NpcGalleryGap + "Capture in progress. Visual review: NOT_REVIEWED.\n", "initial checkpoint")) yield break;

            GameObject stage = null;
            try
            {
                stage = new GameObject("NpcVisualGalleryStage");
                GameObject cameraObject = new GameObject("NpcVisualGalleryCamera");
                cameraObject.transform.SetParent(stage.transform, false);
                Camera cam = cameraObject.AddComponent<Camera>();
                cam.enabled = false;
                cam.cullingMask = 1 << NpcGalleryLayer;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(.13f, .15f, .17f, 1f);
                cam.fieldOfView = 32f;
                cam.nearClipPlane = .03f;
                cam.farClipPlane = 24f;
                cam.allowHDR = false;
                CreateNpcGalleryLight(stage.transform, new Vector3(2f, 3f, 3f), new Color(1f, .95f, .89f), 2.3f);
                CreateNpcGalleryLight(stage.transform, new Vector3(-2f, 2f, 2f), new Color(.89f, .93f, 1f), 1.7f);
                CreateNpcGalleryLight(stage.transform, new Vector3(1f, 3f, -2f), Color.white, 1.6f);

                // First useful set is all four civilian kinds in outfit 0, before variants 2 and 4.
                foreach (int variant in new[] { 0, 2, 4 })
                foreach (CivilianKind kind in new[] { CivilianKind.Man, CivilianKind.Woman, CivilianKind.Child, CivilianKind.Elderly })
                {
                    int seed = unchecked(TestLabConfig.Seed ^ ((int)kind * 7919) ^ (variant * 104729));
                    try { CaptureNpcGallerySpecimen(stage.transform, cam, kind, variant, seed, run, report); }
                    catch (Exception ex)
                    {
                        run.Fault("Specimen " + kind + "/" + variant + " failed: " + ex.GetType().Name);
                    }
                    if (run.ArtifactFault) yield break;
                    // Generated source and staged specimen have already been deactivated and scheduled for destruction.
                    yield return null;
                }
                run.Finished = true;
            }
            finally
            {
                if (stage != null) { stage.SetActive(false); Destroy(stage); }
            }
        }

        private static void CreateNpcGalleryLight(Transform root, Vector3 offset, Color color, float intensity)
        {
            GameObject go = new GameObject("NpcGalleryPointLight");
            go.transform.SetParent(root, false);
            go.transform.position = NpcGalleryOrigin + offset;
            Light l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = color; l.intensity = intensity; l.range = 8f;
            l.shadows = LightShadows.None;
            l.cullingMask = 1 << NpcGalleryLayer;
        }

        private static bool IsNpcGalleryDescendant(Transform node, Transform root)
        {
            for (Transform t = node; t != null; t = t.parent)
                if (t == root) return true;
            return false;
        }

        private void CaptureNpcGallerySpecimen(Transform stage, Camera cam, CivilianKind kind,
            int variant, int seed, GalleryCaptureRun run, ScenarioReport report)
        {
            CivilianProfile profile = CivilianModel.GenerateProfile(seed, kind);
            profile.OutfitVariant = variant;
            RagdollBody source = null;
            GameObject specimen = new GameObject("NpcGallery_" + kind + "_" + variant);
            specimen.transform.SetParent(stage, false);
            try
            {
                // Production visual builder is reused on a temporary offstage source; no registrations.
                // The rendered specimen contains only copied static mesh renderers, never native actors,
                // bodies, colliders, joints, or update components. Source never survives into another frame.
                source = CivilianVisualBuilder.CreateCivilianRagdoll(NpcGalleryOrigin, Quaternion.identity,
                    kind == CivilianKind.Child ? profile.BodyScale : 1f);
                if (source == null || source.Head == null) throw new InvalidOperationException("Missing source rig");
                CivilianVisualBuilder.BuildVisuals(source, in profile);
                Transform srcHead = source.Head.transform;
                Bounds body = default, head = default;
                bool gotBody = false, gotHead = false;
                var eyes = new List<Transform>();
                var eyeRest = new List<Vector3>();
                var eyeRenderers = new List<MeshRenderer>();
                var eyeRestVisible = new List<bool>();
                var eyeIsPupil = new List<bool>();
                foreach (MeshRenderer srcRenderer in source.GetComponentsInChildren<MeshRenderer>())
                {
                    if (srcRenderer == null || !srcRenderer.enabled) continue;
                    MeshFilter mf = srcRenderer.GetComponent<MeshFilter>();
                    if (mf == null || mf.sharedMesh == null) continue;
                    Transform t = srcRenderer.transform;
                    GameObject go = new GameObject(t.name);
                    go.layer = NpcGalleryLayer;
                    go.transform.SetParent(specimen.transform, false);
                    go.transform.SetPositionAndRotation(t.position, t.rotation);
                    go.transform.localScale = t.lossyScale;
                    go.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
                    MeshRenderer dst = go.AddComponent<MeshRenderer>();
                    dst.sharedMaterials = srcRenderer.sharedMaterials;
                    if (!gotBody) { body = dst.bounds; gotBody = true; }
                    else body.Encapsulate(dst.bounds);
                    if (IsNpcGalleryDescendant(t, srcHead))
                    {
                        if (!gotHead) { head = dst.bounds; gotHead = true; }
                        else head.Encapsulate(dst.bounds);
                    }
                    if (t.name.StartsWith("ChildEye_", StringComparison.Ordinal) ||
                        t.name.StartsWith("ChildIris_", StringComparison.Ordinal) ||
                        t.name.StartsWith("ChildPupil_", StringComparison.Ordinal))
                    {
                        eyes.Add(go.transform); eyeRest.Add(go.transform.localScale);
                        eyeRenderers.Add(dst); eyeRestVisible.Add(dst.enabled);
                        eyeIsPupil.Add(t.name.StartsWith("ChildPupil_", StringComparison.Ordinal));
                    }
                }
                source.gameObject.SetActive(false);
                Destroy(source.gameObject);
                source = null;
                if (!gotBody || !gotHead || body.size.y <= .01f || head.size.y <= .01f)
                    throw new InvalidOperationException("Missing render bounds");

                string prefix = kind.ToString().ToLowerInvariant() + "_v" + variant;
                foreach (int angle in new[] { 0, 45, 90 })
                {
                    FrameNpcGalleryCamera(cam, body, angle);
                    CaptureNpcGalleryPng(cam, prefix + "_body_" + angle + ".png",
                        "render-only", kind, variant, seed, "neutral-body", angle, -1f, run, report);
                }
                FrameNpcGalleryCamera(cam, head, 0f);
                CaptureNpcGalleryPng(cam, prefix + "_head.png",
                    "render-only", kind, variant, seed, "neutral-head", 0f, -1f, run, report);

                if (kind == CivilianKind.Child)
                {
                    if (eyes.Count != 6) throw new InvalidOperationException("Expected six actual child eye mesh layers");
                    // Staged sampling of the real pure visual curve; not a live NPC observation.
                    float tMin = -1f, tReturn = -1f, minimum = 1f;
                    for (int i = 0; i <= 720; i++)
                    {
                        float t = i / 120f;
                        float scale = CivilianFacialPresentationModel.ChildBlinkScale(t, seed);
                        if (scale < minimum) { minimum = scale; tMin = t; }
                        if (minimum < .3f && scale >= .9999f) { tReturn = t; break; }
                    }
                    if (tMin < 0f || tReturn < 0f || minimum >= .3f)
                        throw new InvalidOperationException("Staged blink phases not found within six seconds");
                    float[] phaseTimes = { 0f, tMin, tReturn };
                    string[] phases = { "open", "minimum", "reopen" };
                    for (int j = 0; j < phases.Length; j++)
                    {
                        float multiplier = CivilianFacialPresentationModel.ChildBlinkScale(phaseTimes[j], seed);
                        for (int i = 0; i < eyes.Count; i++)
                        {
                            ChildBlinkLayerPose pose = CivilianFacialPresentationModel.ChildBlinkLayer(multiplier, eyeIsPupil[i]);
                            Vector3 rest = eyeRest[i];
                            rest.x *= pose.XMultiplier;
                            rest.y *= pose.YMultiplier;
                            eyes[i].localScale = rest;
                            eyeRenderers[i].enabled = eyeRestVisible[i] && pose.Visible;
                        }
                        CaptureNpcGalleryPng(cam, prefix + "_blink_" + phases[j] + ".png",
                            "staged-visual-curve", kind, variant, seed, "blink-" + phases[j], 0f, phaseTimes[j], run, report);
                    }
                }
            }
            finally
            {
                if (source != null) { source.gameObject.SetActive(false); Destroy(source.gameObject); }
                specimen.SetActive(false);
                Destroy(specimen);
            }
        }

        private static void FrameNpcGalleryCamera(Camera cam, Bounds bounds, float angle)
        {
            // Fit actual world renderer bounds conservatively, with room above head and below feet.
            float horizontalRadius = (float)Math.Sqrt(bounds.extents.x * bounds.extents.x + bounds.extents.z * bounds.extents.z);
            float halfHeight = Math.Max(bounds.extents.y, horizontalRadius * NpcGalleryHeight / NpcGalleryWidth);
            float distance = Math.Max(.12f, halfHeight * 1.30f / (float)Math.Tan(16.0 * Math.PI / 180.0) + horizontalRadius);
            Vector3 direction = Quaternion.Euler(0f, angle, 0f) * Vector3.forward;
            Vector3 position = bounds.center + direction * distance;
            cam.transform.SetPositionAndRotation(position, ModCameraUtil.SafeLookRotation(bounds.center - position, Vector3.up));
        }

        private static void CaptureNpcGalleryPng(Camera cam, string file,
            string coverage, CivilianKind kind, int variant, int seed,
            string pose, float angle, float elapsed, GalleryCaptureRun run, ScenarioReport report)
        {
            if (run.ArtifactFault || !run.Ledger.Begin(file)) return;
            string path = Path.Combine(run.DirectoryPath, file);
            bool ok = PngWriter.CaptureGalleryCameraToPng(cam, path, NpcGalleryWidth, NpcGalleryHeight, out bool uniform, out string digest);
            run.Ledger.Finish(file, ok, uniform, digest);
            if (ok) report.Screenshots.Add(path);
            else TestLabErrorListener.Record("NPC gallery PNG not committed: " + file, false);
            var c = CultureInfo.InvariantCulture;
            Vector3 p = cam.transform.position;
            Quaternion q = cam.transform.rotation;
            run.Rows.Append(string.Join("\t", new[] { file, run.Build, DateTime.UtcNow.ToString("o", c), coverage,
                kind.ToString(), variant.ToString(c), seed.ToString(c), pose, angle.ToString(c),
                elapsed < 0f ? "n/a" : elapsed.ToString("0.0000", c), NpcGalleryWidth.ToString(c),
                NpcGalleryHeight.ToString(c), ok ? "ok" : "failed",
                string.Join(",", p.x.ToString("R", c), p.y.ToString("R", c), p.z.ToString("R", c)),
                string.Join(",", q.x.ToString("R", c), q.y.ToString("R", c), q.z.ToString("R", c), q.w.ToString("R", c)),
                cam.fieldOfView.ToString("R", c), NpcGalleryRig, digest ?? "-", run.Ledger.Note(file) })).Append('\n');
            // A prior complete TSV stays valid if interrupted while publishing the next one.
            TryWriteGalleryArtifact(run, run.Manifest, run.Rows.ToString(), "frame checkpoint: " + file);
        }

        private static bool TryWriteGalleryArtifact(GalleryCaptureRun run, string path, string text, string label)
        {
            bool ok = run.Ledger.TryPublish(label, () =>
            {
                string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllText(temp, text, new UTF8Encoding(false));
                    if (File.Exists(path)) File.Replace(temp, path, null);
                    else File.Move(temp, path);
                    temp = null;
                }
                finally
                {
                    if (temp != null)
                    {
                        try { File.Delete(temp); }
                        catch (Exception ex) { run.Fault("Temporary artifact cleanup: " + ex.GetType().Name); }
                    }
                }
            });
            if (!ok)
            {
                run.ArtifactFault = true;
                TestLabErrorListener.Record("NPC gallery artifact unavailable: " + label, false);
            }
            return ok;
        }

        private static void CompleteNpcGallery(GalleryCaptureRun run, ScenarioReport report)
        {
            var model = run.Ledger;
            try
            {
                if (run.DirectoryPath != null && Directory.Exists(run.DirectoryPath))
                {
                    TryWriteGalleryArtifact(run, Path.Combine(run.DirectoryPath, "index.html"),
                        model.HtmlIndex(report.Seed, run.Build ?? "unknown"), "offline index");
                    bool ready = run.Finished && model.ChecksPass && TestLabErrorListener.ErrorCount == 0 && TestLabErrorListener.ExceptionCount == 0;
                    string summary = NpcGalleryGap + "Rendered PNGs: " + model.WrittenCount + "/" + model.ExpectedCount +
                        ". Render-only status: " + (ready ? "PASS" : "FAIL") + ".\n" +
                        "Uniform RGB: " + model.FlatCount + ". Exact matches to inspect: " + model.UnexpectedMatches +
                        ".\nTechnical capture status: " + (ready ? "PASS" : "FAIL") + ". Visual review: " + VisualCaptureManifestModel.ReviewStatus +
                        ".\nSeed=" + report.Seed.ToString(CultureInfo.InvariantCulture) + "; build=" + run.Build +
                        "; rig=" + NpcGalleryRig + "; resolution=1280x720. Compare only matching metadata.\n" +
                        (ready ? "" : "First issue: " + (model.FirstError ?? "Incomplete or uniformly colored output") +
                        "\nMissing frames: " + model.Missing() + "\n");
                    TryWriteGalleryArtifact(run, Path.Combine(run.DirectoryPath, "coverage.txt"), summary, "final coverage");
                }
            }
            catch (Exception ex) { run.Fault("Finalization failed: " + ex.GetType().Name); }
            finally
            {
                report.ErrorCount = TestLabErrorListener.ErrorCount;
                report.ExceptionCount = TestLabErrorListener.ExceptionCount;
                TestLabErrorListener.CopyRecentErrors(report.Errors);
                report.Passed = run.Finished && model.ChecksPass && report.ErrorCount == 0 && report.ExceptionCount == 0;
                report.FailReason = report.Passed ? "" : model.FirstError ?? (model.FlatCount != 0 ?
                    "Uniform RGB frame detected; see manifest." : "Incomplete render-only capture; see coverage and errors.");
            }
        }

    }
}
