using System;
using System.Collections.Generic;
using DummyWarMod.Simulation;

namespace DummyWarMod.Tests
{
    internal static partial class Program
    {
        private static void TestSaveJsonRoundTripAndDamage()
        {
            var map = new Dictionary<string, object>
            {
                ["text"] = "Кедр \"7\" \\ \n",
                ["n"] = -12,
                ["f"] = 0.1f,
                ["yes"] = true,
                ["none"] = null,
                ["list"] = new List<object> { new Dictionary<string, object> { ["a"] = 1 }, new List<object>() }
            };
            var back = (Dictionary<string, object>)SaveJson.Read(SaveJson.Write(map));
            Assert(SaveJson.GetString(back, "text", "") == "Кедр \"7\" \\ \n", "Text survives");
            Assert(SaveJson.GetInt(back, "n", 0) == -12 && SaveJson.GetFloat(back, "f", 0f) == 0.1f, "Numbers survive");
            Assert(SaveJson.GetBool(back, "yes", false) && back["none"] == null, "Flags survive");
            var list = SaveJson.GetList(back, "list");
            Assert(list.Count == 2 && SaveJson.GetInt((Dictionary<string, object>)list[0], "a", 0) == 1, "Nested objects survive");
            Assert(SaveJson.GetInt(back, "text", 5) == 5 && SaveJson.GetInt(back, "missing", 6) == 6, "Wrong or missing values use the fallback");

            foreach (string bad in new[] { "", "{", "{\"a\":1", "{\"a\" 1}", "[1,]", "\"abc", "{} x", "nope" })
            {
                bool threw = false;
                try { SaveJson.Read(bad); }
                catch (FormatException) { threw = true; }
                Assert(threw, $"Damaged JSON must be reported: '{bad}'");
            }
        }

        private static void TestSquadRosterSurvivesRestart()
        {
            var roster = SquadCampaignModel.CreateDefaultRoster();
            SquadCampaignModel.RecordMissionOutcomeDetailed(roster, true, 5, 12, 1, true);
            SquadCampaignModel.RecruitReplacements(roster, 3);

            var back = SquadCampaignModel.Deserialize(SquadCampaignModel.Serialize(roster));
            Assert(back.CompletedMissions == 1 && back.TotalLosses == 1 && back.Members.Count == 6, "Campaign totals and all six soldiers survive");
            for (int i = 0; i < 6; i++)
            {
                SquadMemberRecord a = roster.Members[i], b = back.Members[i];
                Assert(a.Callsign == b.Callsign && a.Role == b.Role && a.PreferredWeaponId == b.PreferredWeaponId
                    && a.MissionsSurvived == b.MissionsSurvived && a.Kills == b.Kills && a.WoundsSurvived == b.WoundsSurvived
                    && a.ExperienceXp == b.ExperienceXp && a.VeteranLevel == b.VeteranLevel && a.Morale01 == b.Morale01
                    && a.Fatigue01 == b.Fatigue01 && a.Specialization == b.Specialization && a.Alive == b.Alive,
                    $"Soldier {i} ({a.Callsign}) must be saved whole");
            }

            // What the broken version left on disk: totals without soldiers.
            var old = SquadCampaignModel.Deserialize("{\n    \"CompletedMissions\": 4,\n    \"TotalLosses\": 2\n}");
            Assert(old.CompletedMissions == 4 && old.TotalLosses == 2 && old.Members.Count == 0, "Old files are read");
        }
    }
}
