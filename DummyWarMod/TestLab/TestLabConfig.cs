using System;
using System.Collections.Generic;
using System.IO;
using DummyWarMod.Simulation;
using UnityEngine;

namespace DummyWarMod.TestLab
{
    /// <summary>
    /// Parses CLI flags for AI_TEST_LAB & headless execution:
    ///   --test-lab / --test
    ///   --headless (also auto-detected on Unity -batchmode / -nographics)
    ///   --scenario=10v10,50v50,100v100,trenches,hills,buildings,wounded,cover,stability | all | smoke
    ///   --seed=1337
    ///   --timescale=2.5
    ///   --duration=25
    ///   --output=C:\path\to\results
    ///   --screenshots
    ///   --ram-limit-mb=2200
    /// </summary>
    public static class TestLabConfig
    {
        public static readonly string[] AllScenarios =
        {
            "10v10", "50v50", "100v100", "trenches", "hills", "buildings", "cqb_room", "trench_lab", "missions_audit", "wounded", "cover", "civilians", "perfidy", "pow_flow", "realism_audit", "anatomy_audio", "v24_audit", "v25_audit", "optics_audit", "stability"
        };

        public static readonly string[] SmokeScenarios =
        {
            "10v10", "cqb_room", "civilians", "perfidy", "pow_flow", "realism_audit", "anatomy_audio", "v24_audit", "v25_audit"
        };

        public static readonly string[] ExtraScenarios =
        {
            "graphics_audit", "graphics_fps", "graphics_motion", "campaign", "campaign_run", "defence_run", "playtest", "autopilot", "playtest_cqb", "playtest_trench", "playtest_urban", "ui_qa_audit", "gunsmith_audit", "vehicle_audit", "native_vehicle_audit", "bot_pickup_audit", "labyrinth", "labyrinth_mission"
        };

        public static bool AutoRunEnabled { get; private set; }
        public static bool IsHeadless { get; private set; }
        public static bool CaptureScreenshots { get; private set; }
        public static int Seed { get; private set; } = 1337;
        public static bool DeterministicSeedActive { get; set; }
        public static SimRng SeededRng { get; private set; } = new SimRng(1337);
        public static float TimeScale { get; private set; } = 2.5f;
        public static float ScenarioDurationSec { get; private set; } = 25f;
        public static string OutputDir { get; private set; }
        public static readonly List<string> ScenarioQueue = new List<string>();

        public static void ParseCommandLine(string gameRootDir)
        {
            AutoRunEnabled = false;
            IsHeadless = Application.isBatchMode;
            CaptureScreenshots = false;
            Seed = 1337;
            DeterministicSeedActive = false;
            TimeScale = 2.5f;
            ScenarioDurationSec = 25f;
            string parentRoot = Directory.GetParent(gameRootDir)?.FullName;
            string externalSrcReports = !string.IsNullOrEmpty(parentRoot) ? Path.Combine(parentRoot, "src", "TestReports") : null;
            OutputDir = (!string.IsNullOrEmpty(externalSrcReports) && Directory.Exists(Path.Combine(parentRoot, "src")))
                ? Path.Combine(externalSrcReports, "LiveResults")
                : Path.Combine(Path.GetTempPath(), "DummyWar_TestLabResults");
            ScenarioQueue.Clear();

            string[] args = Environment.GetCommandLineArgs();
            string scenarioArg = null;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i] ?? "";
                string low = a.ToLowerInvariant();

                if (low == "--test-lab" || low == "--test" || low == "-testlab")
                {
                    AutoRunEnabled = true;
                }
                else if (low == "--headless" || low == "-nographics" || low == "-batchmode")
                {
                    IsHeadless = true;
                }
                else if (low == "--screenshots" || low == "--screenshot")
                {
                    CaptureScreenshots = true;
                }
                else if (low.StartsWith("--scenario="))
                {
                    AutoRunEnabled = true;
                    scenarioArg = a.Substring("--scenario=".Length).Trim();
                }
                else if (low.StartsWith("--seed="))
                {
                    if (int.TryParse(a.Substring("--seed=".Length), out int s))
                    {
                        Seed = s;
                        DeterministicSeedActive = true;
                    }
                }
                else if (low.StartsWith("--timescale="))
                {
                    if (float.TryParse(a.Substring("--timescale=".Length), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out float ts)
                        && !float.IsNaN(ts) && !float.IsInfinity(ts))
                    {
                        TimeScale = Mathf.Clamp(ts, 0.5f, 8.0f);
                    }
                }
                else if (low.StartsWith("--duration="))
                {
                    if (float.TryParse(a.Substring("--duration=".Length), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out float dur)
                        && !float.IsNaN(dur) && !float.IsInfinity(dur))
                    {
                        float clamped = Mathf.Clamp(dur, 8f, 14400f);
                        if (Mathf.Abs(clamped - dur) > 0.5f)
                        {
                            Plugin.Log?.LogWarning($"[AI_TEST_LAB] --duration={dur:0} clamped to {clamped:0}s (supported 8..14400s).");
                        }
                        ScenarioDurationSec = clamped;
                    }
                }
                else if (low.StartsWith("--output="))
                {
                    string o = a.Substring("--output=".Length).Trim().Trim('"');
                    if (!string.IsNullOrEmpty(o))
                    {
                        try { OutputDir = Path.GetFullPath(o); }
                        catch (Exception ex) { Plugin.Log?.LogWarning($"[AI_TEST_LAB] Invalid --output path '{o}': {ex.Message}"); }
                    }
                }
                else if (low.StartsWith("--ram-limit-mb="))
                {
                    if (int.TryParse(a.Substring("--ram-limit-mb=".Length), out int mb) && mb >= 800)
                    {
                        ModConfig.RamLimitMb.Value = mb;
                    }
                }
            }

            if (AutoRunEnabled)
            {
                DeterministicSeedActive = true;
                Reseed(Seed);
                ResolveScenarios(scenarioArg);

                // In headless mode, disable GPU-heavy systems & audio cleanly
                if (IsHeadless)
                {
                    ModConfig.BloodFieldAtlas.Value = 0;
                    ModConfig.BloodSimDivisor.Value = 0;
                    ModConfig.UltraLookMode.Value = 2;
                    ModConfig.ShadowMode.Value = 0;
                    ModConfig.ShadowDistance.Value = 0f;
                    ModConfig.DisableDynamicLights.Value = true;
                    ModConfig.DisableReflectionProbe.Value = true;
                    ModConfig.DisableDecorVfx.Value = true;
                    ModConfig.HideGrassAndWeeds.Value = true;
                    ModConfig.FootprintThrottle.Value = 0;
                    ModConfig.FleshDamageMode.Value = 0;
                    ModConfig.RenderScale.Value = 1.0f;
                    ModConfig.RenderTargetHeight.Value = 0;
                }
            }
        }

        public static void ReseedRngOnly(int seed)
        {
            SeededRng = new SimRng(seed);
        }

        public static void Reseed(int seed)
        {
            Seed = seed;
            SeededRng = new SimRng(seed);
        }

        private static void ResolveScenarios(string raw)
        {
            ScenarioQueue.Clear();
            if (string.IsNullOrEmpty(raw) || raw.Equals("smoke", StringComparison.OrdinalIgnoreCase))
            {
                ScenarioQueue.AddRange(SmokeScenarios);
                return;
            }
            if (raw.Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                ScenarioQueue.AddRange(AllScenarios);
                return;
            }
            string[] parts = raw.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i].Trim().ToLowerInvariant();
                if (string.IsNullOrEmpty(p)) continue;
                if (!IsKnownScenario(p))
                {
                    Plugin.Log?.LogWarning($"[AI_TEST_LAB] Unknown scenario '{p}' will fall back to default 10v10 skirmish.");
                }
                ScenarioQueue.Add(p);
            }
            if (ScenarioQueue.Count == 0) ScenarioQueue.Add("10v10");
        }

        public static bool IsKnownScenario(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            for (int i = 0; i < AllScenarios.Length; i++)
                if (string.Equals(AllScenarios[i], name, StringComparison.OrdinalIgnoreCase)) return true;
            for (int i = 0; i < ExtraScenarios.Length; i++)
                if (string.Equals(ExtraScenarios[i], name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }
}
