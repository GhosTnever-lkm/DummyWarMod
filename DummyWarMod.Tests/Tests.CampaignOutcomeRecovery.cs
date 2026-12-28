using System;
using System.IO;
using System.Linq;
using DummyWarMod.Simulation;

namespace DummyWarMod.Tests
{
    internal static partial class Program
    {
        private static void TestCampaignOutcomeRecovery()
        {
            CheckCampaignOutcomeValues();
            CheckCampaignOutcomeBackup();
            CheckCampaignDamagedSinceLoad();
            CheckCampaignInvalidWrite();
            CheckCampaignExactOutcomeTokens();
            CheckCampaignExactOutcomeBackup();
            CheckCampaignExactOutcomeRotation();
            CheckCampaignDuplicateOutcomeValues();
            CheckCampaignDuplicateOutcomeProtection();
        }

        private static void CheckCampaignOutcomeValues()
        {
            foreach (string token in new[] { "4", "-1", "2147483648", "1.5", "0.5", "\"1\"", "\"Running\"", "null", "true", "[]", "{}" })
            {
                bool rejected = false;
                try { SquadCampaignModel.Deserialize("{\"Members\":[{}],\"Outcome\":" + token + "}"); }
                catch (FormatException) { rejected = true; }
                Assert(rejected, "An explicit invalid campaign Outcome must be rejected: " + token);
            }

            var legacy = SquadCampaignModel.Deserialize("{\"Members\":[{\"Callsign\":\"Legacy\"}]}");
            Assert(legacy.Outcome == CampaignOutcome.NotStarted && legacy.Members.Single().Callsign == "Legacy",
                "An omitted Outcome is valid for old squad saves");
            foreach (int code in new[] { 0, 1, 2, 3 })
            {
                var saved = SquadCampaignModel.Deserialize("{\"Members\":[{}],\"Outcome\":" + code + "}");
                Assert((int)saved.Outcome == code, "Supported outcome is preserved: " + code);
            }
        }

        private static void WithOutcomeFixture(Action<string> check)
        {
            string dir = Path.Combine(Path.GetTempPath(), "DummyWar_Outcome_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try { check(Path.Combine(dir, "campaign.json")); }
            finally { Directory.Delete(dir, true); }
        }

        private static void CheckCampaignOutcomeBackup() => WithOutcomeFixture(path =>
        {
            File.WriteAllText(path, "{\"Outcome\":99,\"Day\":2}");
            File.WriteAllText(path + ".bak", "{\"Outcome\":1,\"Day\":41,\"Members\":[{\"Id\":7,\"Callsign\":\"Reserve\"}]}");
            byte[] backup = File.ReadAllBytes(path + ".bak");
            byte[] damaged = File.ReadAllBytes(path);
            int failures = 0;
            var restored = CampaignSaveFiles.Load(path, out bool recovered, (failedPath, error) =>
            {
                Assert(failedPath == path && error is FormatException, "Log the invalid primary");
                failures++;
            });
            Assert(recovered && failures == 1 && restored.Outcome == CampaignOutcome.Running && restored.Day == 41
                && restored.Members.Single().Id == 7, "Recover the actual squad and progress, not a fresh campaign");

            restored.Day = 42;
            Directory.CreateDirectory(path + ".tmp");
            Assert(!CampaignSaveFiles.TrySave(path, restored, recovered, out Exception error) && error != null,
                "Report a failed recovery save");
            Assert(damaged.SequenceEqual(File.ReadAllBytes(path)) && backup.SequenceEqual(File.ReadAllBytes(path + ".bak")),
                "A failed recovery save must not change either original file");
            Directory.Delete(path + ".tmp");
            Assert(CampaignSaveFiles.TrySave(path, restored, recovered, out error), "Retry after recovery: " + error);
            Assert(backup.SequenceEqual(File.ReadAllBytes(path + ".bak")), "Do not rotate the rejected primary onto the backup");
            var current = CampaignSaveFiles.Load(path, out bool fromBackup);
            Assert(!fromBackup && current.Day == 42 && current.Members.Single().Callsign == "Reserve", "Reopen the repaired primary");

            byte[] repaired = File.ReadAllBytes(path);
            current.Day = 43;
            Assert(CampaignSaveFiles.TrySave(path, current, fromBackup, out error), "Resume normal saving: " + error);
            Assert(repaired.SequenceEqual(File.ReadAllBytes(path + ".bak")), "A subsequent healthy primary rotates normally");
        });

        private static void CheckCampaignDamagedSinceLoad() => WithOutcomeFixture(path =>
        {
            File.WriteAllText(path, "{\"Outcome\":2,\"Day\":8}");
            File.WriteAllText(path + ".bak", "{\"Outcome\":2,\"Day\":7}");
            byte[] backup = File.ReadAllBytes(path + ".bak");
            var current = CampaignSaveFiles.Load(path, out bool recovered);
            Assert(!recovered && current.Day == 8, "Start from the good primary");
            File.WriteAllText(path, "{\"Outcome\":\"broken\"}");
            current.Day = 9;
            Assert(CampaignSaveFiles.TrySave(path, current, recovered, out Exception error), "Save despite damaged old primary: " + error);
            Assert(backup.SequenceEqual(File.ReadAllBytes(path + ".bak")), "Never rotate a primary damaged since load onto the last good backup");
            Assert(CampaignSaveFiles.Load(path, out recovered).Day == 9 && !recovered, "New progress reaches disk");
        });

        private static void CheckCampaignInvalidWrite() => WithOutcomeFixture(path =>
        {
            File.WriteAllText(path, "{\"Outcome\":2,\"Day\":8}");
            File.WriteAllText(path + ".bak", "{\"Outcome\":2,\"Day\":7}");
            byte[] primary = File.ReadAllBytes(path);
            byte[] backup = File.ReadAllBytes(path + ".bak");
            var current = CampaignSaveFiles.Load(path, out bool recovered);
            current.Outcome = (CampaignOutcome)99;
            Assert(!CampaignSaveFiles.TrySave(path, current, recovered, out Exception error) && error != null,
                "Reject a candidate save the loader would reject");
            Assert(primary.SequenceEqual(File.ReadAllBytes(path)) && backup.SequenceEqual(File.ReadAllBytes(path + ".bak")),
                "An invalid candidate cannot change either healthy generation");
        });

        private static readonly string[] InvalidExactOutcomeTokens =
        {
            "3.0000000000000001", "1e-400", "-1e-400", "0.99999999999999999",
            "2.0000000000000001", "+2", "02", "-00", "2.", "2.e0", ".2e1",
            "2e+400", "1e9223372036854775808", "1e-9223372036854775809",
            "0.00000000000000000000001", "-0.00000000000000000000001"
        };

        private static void CheckCampaignExactOutcomeTokens()
        {
            var accepted = new (string Token, int Outcome)[]
            {
                ("2.0", 2), ("2e0", 2), ("20e-1", 2), ("0.02e2", 2), ("300e-2", 3),
                ("1.0000e+000", 1), ("1e+" + new string('0', 1024), 1),
                ("-0", 0), ("-0.000e-500", 0), ("0.0e+500", 0),
                ("0e9223372036854775808", 0), ("-0e-9223372036854775809", 0)
            };
            foreach (var fixture in accepted)
            {
                var roster = SquadCampaignModel.Deserialize("{\"Outcome\":" + fixture.Token + ",\"Members\":[{}]}");
                Assert((int)roster.Outcome == fixture.Outcome, "Valid exact equivalent outcome is accepted: " + fixture.Token);
            }

            // The common reader and unrelated fields retain their existing number normalization.
            var common = (System.Collections.Generic.Dictionary<string, object>)SaveJson.Read("{\"n\":2.0,\"fraction\":1.5}");
            Assert(common["n"] is double && SaveJson.GetInt(common, "n", -1) == 2 &&
                SaveJson.GetInt(common, "fraction", -1) == 1, "Ordinary save fields still use the existing double reader");
            var other = SquadCampaignModel.Deserialize("{\"Outcome\":2,\"Day\":12.5,\"Members\":[{}]}");
            Assert(other.Day == 12, "Other campaign numbers retain legacy normalization");

            foreach (string token in InvalidExactOutcomeTokens)
            {
                bool rejected = false;
                try { SquadCampaignModel.Deserialize("{\"Outcome\":" + token + ",\"Members\":[{}]}"); }
                catch (FormatException) { rejected = true; }
                Assert(rejected, "Outcome tokens must be valid JSON numbers and mathematically exact enum values: " + token);
            }
        }

        private static void CheckCampaignExactOutcomeBackup() => WithOutcomeFixture(path =>
        {
            File.WriteAllText(path + ".bak", "{\"Outcome\":2,\"Day\":17}");
            byte[] backup = File.ReadAllBytes(path + ".bak");
            foreach (string token in InvalidExactOutcomeTokens)
            {
                File.WriteAllText(path, "{\"Outcome\":" + token + ",\"Members\":[{}]}");
                var loaded = CampaignSaveFiles.Load(path, out bool recovered);
                Assert(recovered && loaded.Outcome == CampaignOutcome.Won && loaded.Day == 17,
                    "Corrupt outcome must recover actual backup: " + token);
                Assert(CampaignSaveFiles.TrySave(path, loaded, recovered, out Exception error), "Can save backup recovery: " + error);
                Assert(backup.SequenceEqual(File.ReadAllBytes(path + ".bak")), "Keep previous good backup: " + token);
            }
        });

        private static void CheckCampaignExactOutcomeRotation() => WithOutcomeFixture(path =>
        {
            File.WriteAllText(path + ".bak", "{\"Outcome\":2,\"Day\":17}");
            byte[] backup = File.ReadAllBytes(path + ".bak");
            var healthy = SquadCampaignModel.Deserialize("{\"Outcome\":2,\"Day\":18}");
            foreach (string token in InvalidExactOutcomeTokens)
            {
                File.WriteAllText(path, "{\"Outcome\":" + token + ",\"Members\":[{}]}");
                Assert(CampaignSaveFiles.TrySave(path, healthy, false, out Exception error), "Can replace newly damaged primary: " + error);
                Assert(backup.SequenceEqual(File.ReadAllBytes(path + ".bak")), "Bad outcome cannot be rotated onto the good backup: " + token);
                Assert(CampaignSaveFiles.Load(path, out bool recovered).Day == 18 && !recovered, "Reopen good primary");
            }
        });

        private static readonly string[] DuplicateOutcomeJson =
        {
            "{\"Outcome\":2,\"Outcome\":2}",
            "{\"Outcome\":3,\"Outcome\":0}",
            "{\"Outcome\":3,\"Outc\\u006fme\":0}",
            "{\"\\u004futcome\":2,\"Outcome\":2}"
        };

        private static void CheckCampaignDuplicateOutcomeValues()
        {
            // Other fields and nested keys still use their existing last-value-wins behavior.
            var generic = (System.Collections.Generic.Dictionary<string, object>)SaveJson.Read("{\"Outcome\":0,\"Outcome\":2}");
            Assert(SaveJson.GetInt(generic, "Outcome", -1) == 2, "Generic reader behavior is unchanged");
            var nested = SquadCampaignModel.Deserialize("{\"Outcome\":2,\"Day\":4,\"Day\":6,\"Members\":[{\"Outcome\":0,\"Outcome\":\"ignored\"}]}");
            Assert(nested.Outcome == CampaignOutcome.Won && nested.Day == 6 && nested.Members.Count == 1,
                "Only a repeated top-level campaign Outcome is rejected");
            foreach (string json in DuplicateOutcomeJson)
            {
                bool rejected = false;
                try { SquadCampaignModel.Deserialize(json); }
                catch (FormatException) { rejected = true; }
                Assert(rejected, "Ambiguous or repeated Outcome is corruption: " + json);
            }
        }

        private static void CheckCampaignDuplicateOutcomeProtection() => WithOutcomeFixture(path =>
        {
            File.WriteAllText(path + ".bak", "{\"Outcome\":2,\"Day\":17}");
            byte[] backup = File.ReadAllBytes(path + ".bak");
            foreach (string json in DuplicateOutcomeJson)
            {
                File.WriteAllText(path, json);
                var loaded = CampaignSaveFiles.Load(path, out bool recovered);
                Assert(recovered && loaded.Outcome == CampaignOutcome.Won && loaded.Day == 17,
                    "A repeated outcome must recover actual backup: " + json);
                Assert(CampaignSaveFiles.TrySave(path, loaded, recovered, out Exception error), "Can save recovery: " + error);
                Assert(backup.SequenceEqual(File.ReadAllBytes(path + ".bak")), "Keep the good backup after recovery");

                // Simulate corruption after a healthy load, before the next save.
                var healthy = CampaignSaveFiles.Load(path, out bool healthyFromBackup);
                Assert(!healthyFromBackup, "Repair was published to the primary");
                File.WriteAllText(path, json);
                Assert(CampaignSaveFiles.TrySave(path, healthy, healthyFromBackup, out error), "Can replace damaged primary: " + error);
                Assert(backup.SequenceEqual(File.ReadAllBytes(path + ".bak")), "Repeated outcome cannot rotate onto a good backup");
            }
        });
    }
}
