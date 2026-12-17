using System;
using System.IO;
using DummyWarMod.Simulation;

namespace DummyWarMod.Tests
{
    internal static partial class Program
    {
        private static void TestSoldierBeliefModelAlertLevelsAndSearchDecay()
        {
            var belief = new SoldierBeliefModel();
            Assert(belief.Alert == AlertLevel.Unaware, "Fresh soldier must start Unaware");

            // 1. Calm Unaware sentry has slower baseline reaction multiplier (1.35x)
            var snapCalm = belief.Step(0.5f, 1.0f, new SimVec3(0f, 0f, 0f), false, false, false, 0.6f);
            Assert(snapCalm.Alert == AlertLevel.Unaware && snapCalm.ReactionDelayMultiplier > 1.25f,
                $"Unaware soldier should react slower (~1.35x), got {snapCalm.ReactionDelayMultiplier:0.00}");

            // 2. Hearing soft footsteps elevates Unaware -> Suspicious with fuzzy (non-GPS!) position
            SimVec3 trueStep = new SimVec3(12f, 0f, 6f);
            belief.ObserveAcousticCue(BeliefSourceKind.Footstep, trueStep, 0.35f, 13.4f, 2.0f, 777);
            Assert(belief.Alert == AlertLevel.Suspicious, $"Soft footstep should raise AlertLevel to Suspicious (got {belief.Alert})");
            float errDist = SimVec3.FlatDistance(belief.State.BelievedEnemyPos, trueStep);
            Assert(errDist > 0.5f && errDist <= 10f, $"Acoustic footstep belief must be fuzzy, not wallhack GPS (err={errDist:0.00}m)");

            // 3. Gunshot cue elevates Suspicious -> Alerted with search active
            belief.ObserveAcousticCue(BeliefSourceKind.Gunshot, new SimVec3(25f, 0f, 0f), 0.80f, 25f, 4.0f, 888);
            var snapAlert = belief.Step(0.25f, 4.25f, new SimVec3(0f, 0f, 0f), false, false, false, 0.7f);
            Assert(snapAlert.Alert == AlertLevel.Alerted && snapAlert.ShouldSearchLastKnown,
                "Gunshot must elevate to Alerted with active sector search");
            Assert(snapAlert.ReactionDelayMultiplier < 0.95f, "Alerted soldier must react faster than Unaware");

            // 4. Direct visual sight elevates immediately to Combat (0.78x reaction speed) and resists acoustic overwrite!
            SimVec3 seenPos = new SimVec3(15f, 0f, 2f);
            belief.ObserveDirectSight(seenPos, 2, 6.0f);
            Assert(belief.Alert == AlertLevel.Combat && belief.State.PositionUncertaintyM < 1.2f, "Direct sight -> Combat");
            belief.ObserveAcousticCue(BeliefSourceKind.Footstep, new SimVec3(-30f, 0f, -30f), 0.7f, 30f, 7.0f, 999);
            Assert(SimVec3.FlatDistance(belief.State.BelievedEnemyPos, seenPos) < 0.1f,
                "Fuzzy acoustic cue must NOT overwrite fresh (<2.5s) DirectSight belief!");

            // 5. Losing sight steps Combat -> Alerted, and visually clearing believed sector collapses belief cleanly
            for (int i = 0; i < 20; i++)
            {
                belief.Step(0.25f, 7.5f + i * 0.25f, new SimVec3(0f, 0f, 0f), false, false, true, 0.6f);
            }
            Assert(!belief.State.HasThreatBelief, "Visually clearing believed sector must clear stale threat belief");
            Assert(belief.Alert < AlertLevel.Combat, "Alert must step down after losing sight & clearing sector");

            // 6. Prolonged quiet returns AlertLevel cleanly all the way to Unaware
            for (int i = 0; i < 60; i++)
            {
                belief.Step(0.5f, 15f + i * 0.5f, new SimVec3(0f, 0f, 0f), false, false, false, 0.6f);
            }
            Assert(belief.Alert == AlertLevel.Unaware, $"Long calm period must de-escalate to Unaware (got {belief.Alert})");
        }

        private static void TestUtilityAiRebalanceNoFlankMonopolyAndLowJitter()
        {
            var mem = new WitnessMemory();
            int flankCount = 0;
            int holdCount = 0;
            int pushCount = 0;
            int ambushCount = 0;
            int suppressCount = 0;
            const int samples = 240;

            for (int i = 0; i < samples; i++)
            {
                BotTraits tr = BotPersonalityModel.GenerateTraits(500 + i * 13, i % 10 == 0, i % 10 == 5);
                SoldierSkillProfile sk = BotPersonalityModel.GenerateSkillProfile(500 + i * 13, in tr);
                IntentCommitmentState commit = default;
                var sit = new SituationInput
                {
                    Morale = 78f,
                    Suppression = (i % 4) * 0.10f,
                    NearbyAllies = 2 + (i % 3),
                    NearbyEnemies = 2 + (i % 2),
                    NearestEnemyDist = (i % 2 == 0) ? 14f : 26f,
                    HasCover = (i % 3) != 0,
                    HasGrenades = true,
                    InCloseQuarters = (i % 2 == 0)
                };
                var dec = BotPersonalityModel.EvaluateSituationWithCommitment(in tr, mem, in sk, ref commit, in sit, 15f, 500 + i, useSoftmax: true);
                switch (dec.Intent)
                {
                    case TacticalIntent.FlankAndEnvelope: flankCount++; break;
                    case TacticalIntent.HoldAndEngage: holdCount++; break;
                    case TacticalIntent.AggressivePush: pushCount++; break;
                    case TacticalIntent.AmbushCorner: ambushCount++; break;
                    case TacticalIntent.SuppressForSquad: suppressCount++; break;
                }
            }

            float flankShare = flankCount / (float)samples;
            Assert(flankShare < 0.36f, $"Flank must NOT monopolize Utility AI (was 64%, expected <36%, got {flankShare * 100f:0.1}%)");
            Assert(holdCount >= 30 && (pushCount + ambushCount + suppressCount) >= 40,
                $"Expected healthy mix of Hold ({holdCount}), Push ({pushCount}), Ambush ({ambushCount}), Suppress ({suppressCount}), Flank ({flankCount})");

            // Strong commitment hysteresis: noisy 0.25s updates over 60 seconds should produce <= 4 switches/min!
            BotTraits disc = BotPersonalityModel.GenerateTraits(42, false, false);
            SoldierSkillProfile sk42 = BotPersonalityModel.GenerateSkillProfile(42, in disc);
            IntentCommitmentState c = default;
            int switches = 0;
            TacticalIntent prev = TacticalIntent.HoldAndEngage;
            for (int tick = 0; tick < 240; tick++)
            {
                float t = tick * 0.25f;
                var sit = new SituationInput
                {
                    Morale = 76f + (tick % 3) * 2f,
                    Suppression = 0.12f + (tick % 4) * 0.04f,
                    NearbyAllies = 2,
                    NearbyEnemies = 2,
                    NearestEnemyDist = 15f + (tick % 3) * 1.5f,
                    HasCover = true,
                    InCloseQuarters = true
                };
                bool had = c.HasCommitted;
                var dec = BotPersonalityModel.EvaluateSituationWithCommitment(in disc, mem, in sk42, ref c, in sit, t, 42, useSoftmax: true);
                if (had && dec.Intent != prev) switches++;
                prev = dec.Intent;
            }
            Assert(switches <= 4, $"Hysteresis must keep switches/min/bot <= 4 under steady CQB noise (got {switches})");
        }

        private static void TestAudioV26PostClamp01PcmMakeupLoudnessHierarchy()
        {
            // Verify real played RMS AFTER PCM makeup gain AND vanilla Acoustics.Play's Clamp01(AudioSource.volume)!
            var vssProf = TacticalAudioModel.GetWeaponLoudnessProfile("vss", false, false, true, true, 295f, 0.0168f);
            var akmProf = TacticalAudioModel.GetWeaponLoudnessProfile("akm", false, false, false, false, 715f, 0.0079f);
            var scarProf = TacticalAudioModel.GetWeaponLoudnessProfile("scarh", false, false, false, false, 795f, 0.0096f);
            var awmProf = TacticalAudioModel.GetWeaponLoudnessProfile("awm", false, false, true, false, 936f, 0.0162f);
            var m82Prof = TacticalAudioModel.GetWeaponLoudnessProfile("m82", false, false, true, false, 853f, 0.045f);

            float EvalPlayed(float rawRms, in WeaponLoudnessProfile p, float vanillaMult)
            {
                float makeup = TacticalAudioModel.ComputePcmMakeupGain(rawRms, in p);
                // Approximate RMS after soft-limited makeup
                float postRms = TacticalAudioModel.ApplySoftLimitedMakeup(rawRms, makeup);
                float lvl = TacticalAudioModel.ComputeRmsCompensatedShotLevel(postRms, in p);
                return TacticalAudioModel.EvaluateEffectivePlayedRmsLinear(postRms, lvl, vanillaMult);
            }

            float vssPlayed = EvalPlayed(0.313f, in vssProf, 0.42f);  // Source -10.1 dBFS, vanilla Suppressed x0.42
            float akmPlayed = EvalPlayed(0.110f, in akmProf, 1.00f);  // Source -19.2 dBFS
            float scarPlayed = EvalPlayed(0.109f, in scarProf, 1.10f); // Source -19.3 dBFS
            float awmPlayed = EvalPlayed(0.110f, in awmProf, 1.10f);  // Source -19.2 dBFS
            float m82Played = EvalPlayed(0.110f, in m82Prof, 1.10f);  // Source -19.2 dBFS

            Assert(vssPlayed < akmPlayed * 0.5f, $"VSS ({vssPlayed:0.000}) must be far quieter than AKM ({akmPlayed:0.000})");
            Assert(akmPlayed < scarPlayed, $"AKM ({akmPlayed:0.000}) must be quieter than SCAR-H ({scarPlayed:0.000})");
            Assert(scarPlayed < awmPlayed, $"SCAR-H ({scarPlayed:0.000}) must be quieter than AWM ({awmPlayed:0.000})");
            Assert(awmPlayed < m82Played, $"AWM ({awmPlayed:0.000}) must be quieter than Barrett M82 ({m82Played:0.000})");
            Assert(m82Played > vssPlayed * 5.0f, $"Barrett M82 ({m82Played:0.000}) must be >5x (+14dB) louder than VSS ({vssPlayed:0.000}) even under Clamp01!");
        }

        private static void TestVersion260ConsistencyAndChangelogHealth()
        {
            string modRoot = FindModSourceDirectory();
            string srcRoot = Path.GetDirectoryName(modRoot);
            string pluginSrc = File.ReadAllText(Path.Combine(modRoot, "Plugin.cs"));
            Assert(pluginSrc.Contains("PluginVersion = \"2.6.0\""), "Plugin.cs must be unified to version 2.6.0");

            string archSrc = File.ReadAllText(Path.Combine(srcRoot, "docs", "ARCHITECTURE.md"));
            Assert(archSrc.Contains("`2.6.0`"), "ARCHITECTURE.md must reference version 2.6.0");

            string clPath = Path.Combine(srcRoot, "docs", "CHANGELOG.md");
            byte[] clBytes = File.ReadAllBytes(clPath);
            for (int i = 0; i < clBytes.Length; i++)
                Assert(clBytes[i] != 0, "CHANGELOG.md must contain zero corrupt NUL (0x00) bytes");
            string clText = File.ReadAllText(clPath);
            Assert(clText.Contains("v2.6.0") && clText.Contains("SoldierBeliefModel"),
                "CHANGELOG.md must document v2.6.0 and recent commits");

            string tactSrc = File.ReadAllText(Path.Combine(modRoot, "Tactics", "TacticalCombatManager.cs"));
            Assert(tactSrc.Contains("SoldierBeliefModel") && tactSrc.Contains("WasInCloseQuarters"),
                "TacticalCombatManager must wire SoldierBeliefModel and InCloseQuarters hysteresis");
        }
    }
}
