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
            var r = CampaignModel.StartNew(null);
            var results = new System.Collections.Generic.List<SoldierBattleResult>();
            foreach (SquadMemberRecord m in CampaignModel.TeamInOrder(r))
                results.Add(new SoldierBattleResult { SoldierId = m.Id, Alive = results.Count != 2, Kills = results.Count, Severity = results.Count == 3 ? 0.9f : 0f });
            CampaignModel.FinishBattle(r, CampaignModel.Stages[0].Options[0], results, true, true);

            string saved = SquadCampaignModel.Serialize(r);
            SquadCampaignRoster back = SquadCampaignModel.Deserialize(saved);
            Assert(SquadCampaignModel.Serialize(back) == saved, "Loading and saving again must give the same file");
            Assert(back.Outcome == CampaignOutcome.Running && back.Stage == 1 && back.Day == r.Day && back.Intel && back.Reserves == r.Reserves
                && back.Members.Count == 8 && back.Fallen.Count == 1 && back.Journal.Count == 2, "Campaign progress survives");
            for (int i = 0; i < 8; i++)
            {
                SquadMemberRecord a = r.Members[i], b = back.Members[i];
                Assert(a.Id == b.Id && a.Callsign == b.Callsign && a.Role == b.Role && a.PreferredWeaponId == b.PreferredWeaponId
                    && a.MissionsSurvived == b.MissionsSurvived && a.Kills == b.Kills && a.WoundsSurvived == b.WoundsSurvived
                    && a.ExperienceXp == b.ExperienceXp && a.VeteranLevel == b.VeteranLevel && a.Morale01 == b.Morale01
                    && a.Fatigue01 == b.Fatigue01 && a.WoundedDays == b.WoundedDays && a.Deployed == b.Deployed,
                    $"Soldier {i} ({a.Callsign}) must be saved whole");
            }
        }
    }
}
