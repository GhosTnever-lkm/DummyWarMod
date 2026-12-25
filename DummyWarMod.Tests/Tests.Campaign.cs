using System;
using System.Collections.Generic;
using DummyWarMod.Simulation;

namespace DummyWarMod.Tests
{
    internal static partial class Program
    {
        private static List<SoldierBattleResult> CampaignResults(SquadCampaignRoster r, Func<SquadMemberRecord, SoldierBattleResult> how = null)
        {
            var list = new List<SoldierBattleResult>();
            foreach (SquadMemberRecord m in CampaignModel.TeamInOrder(r))
            {
                SoldierBattleResult res = how != null ? how(m) : new SoldierBattleResult { Alive = true, Kills = 1 };
                res.SoldierId = m.Id;
                list.Add(res);
            }
            return list;
        }

        private static CampaignOption CampaignFirst(SquadCampaignRoster r) => CampaignModel.CurrentStage(r).Options[0];

        private static void TestZoneGarrison()
        {
            Assert(ZoneGarrisonModel.GuardsNeeded(8) == 3 && ZoneGarrisonModel.GuardsNeeded(3) == 2 && ZoneGarrisonModel.GuardsNeeded(1) == 1 && ZoneGarrisonModel.GuardsNeeded(0) == 0, "Wrong guard size");
            Assert(ZoneGarrisonModel.GuardRadius(5.5f) < 5.5f, "Guards may leave the zone");
            var s = new List<GarrisonSoldier>
            {
                new GarrisonSoldier { GuardsZone = true, Available = true, DistanceM = 1f },
                new GarrisonSoldier { GuardsZone = true, Available = false, DistanceM = 1f },
                new GarrisonSoldier { Available = true, DistanceM = 12f },
                new GarrisonSoldier { Available = false, DistanceM = 2f },
                new GarrisonSoldier { Available = true, DistanceM = 7f }
            };
            Assert(ZoneGarrisonModel.PickReplacement(s) == 4, "The nearest free man must replace a fallen guard");
            s[4] = new GarrisonSoldier { GuardsZone = true, Available = true };
            Assert(ZoneGarrisonModel.PickReplacement(s) == -1, "A complete guard must not grow");
            Assert(ZoneGarrisonModel.PickReplacement(new List<GarrisonSoldier>()) == -1, "Empty squad");
            float quiet = 0f;
            Assert(!ZoneGarrisonModel.IsWaveBroken(0, 11f, ref quiet) && !ZoneGarrisonModel.IsWaveBroken(1, 5f, ref quiet) && quiet == 0f, "An attacker must reset the wait");
            Assert(!ZoneGarrisonModel.IsWaveBroken(0, 6f, ref quiet) && ZoneGarrisonModel.IsWaveBroken(0, 6f, ref quiet), "A wave without attackers must end");
        }

        private static void TestCampaignStartAndTeam()
        {
            foreach (CampaignStage s in CampaignModel.Stages)
                foreach (CampaignOption o in s.Options)
                {
                    MissionDefinition m = MissionCatalog.FindById(o.MissionId);
                    Assert(m != null, "Unknown campaign mission " + o.MissionId);
                    Assert(m.AllyCount - m.WoundedVipCount >= CampaignModel.TeamSize, o.MissionId + " has no room for the whole team");
                }

            var r = CampaignModel.StartNew(null);
            Assert(r.Members.Count == CampaignModel.SquadSize && CampaignModel.DeployedCount(r) == CampaignModel.TeamSize, "Full squad, full team");
            var names = new HashSet<string>();
            var ids = new HashSet<int>();
            foreach (SquadMemberRecord m in r.Members)
            {
                Assert(names.Add(m.Callsign) && ids.Add(m.Id), "Callsigns and numbers must be unique");
                Assert(Array.IndexOf(SquadCampaignModel.WeaponsFor(m.Role), m.PreferredWeaponId) == 0, "Recruits get the weapon of their role");
            }
            Assert(CampaignModel.TeamInOrder(r)[0].Role == SquadCampaignModel.RoleCommander, "The commander leads");

            SquadMemberRecord resting = r.Members.Find(m => !m.Deployed);
            Assert(!CampaignModel.ToggleDeployed(r, resting), "The team cannot exceed its limit");
            Assert(CampaignModel.ToggleDeployed(r, r.Members[0]) && CampaignModel.ToggleDeployed(r, resting), "Soldiers can be swapped");
            r.Members[0].WoundedDays = 1;
            CampaignModel.ToggleDeployed(r, resting);
            Assert(!CampaignModel.ToggleDeployed(r, r.Members[0]), "A wounded soldier stays home");

            foreach (SquadMemberRecord m in r.Members) m.Deployed = false;
            Assert(CampaignModel.WhyCannotFightRu(r) != null, "An empty team cannot go");
            for (int i = 0; i < r.Members.Count; i++) r.Members[i].WoundedDays = i < 7 ? 2 : 0;
            CampaignModel.PickTeam(r, rebuild: true);
            Assert(CampaignModel.DeployedCount(r) == 1 && CampaignModel.WhyCannotFightRu(r) == null, "The last man standing may still fight");

            // A squad saved before the campaign existed joins it.
            var old = SquadCampaignModel.Deserialize("{\"CompletedMissions\":4,\"Members\":[{\"Callsign\":\"Старый\",\"Role\":\"Снайпер\",\"Kills\":9,\"Alive\":true},{\"Callsign\":\"Мёртвый\",\"Alive\":false}]}");
            Assert(old.Outcome == CampaignOutcome.NotStarted && old.Members.Count == 1 && old.Members[0].Id > 0, "Old squad is read, the dead are dropped");
            var joined = CampaignModel.StartNew(old);
            Assert(joined.Members.Count == CampaignModel.SquadSize && joined.Members[0].Kills == 9 && joined.CompletedMissions == 0, "Old soldiers keep their record");
        }

        private static void TestCampaignLinksBattles()
        {
            var r = CampaignModel.StartNew(null);
            MissionDefinition original = MissionCatalog.FindById("m01_house_assault");
            MissionDefinition def = CampaignModel.BuildBattle(r, CampaignFirst(r));
            Assert(def.IsCampaign && def.EnemyCount == original.EnemyCount - CampaignModel.Stages[0].EnemyEase && def.AllyCount == original.AllyCount, "The first battle has fewer enemies than the ordinary mission");
            Assert(!original.IsCampaign, "The catalog must stay untouched");

            // A place the squad cannot fill stays empty.
            CampaignModel.ToggleDeployed(r, r.Members.Find(m => m.Deployed));
            Assert(CampaignModel.BuildBattle(r, CampaignFirst(r)).AllyCount == original.AllyCount - 1, "Missing soldiers are missed in battle");
            CampaignModel.PickTeam(r, rebuild: false);

            CampaignReport lost = CampaignModel.FinishBattle(r, CampaignFirst(r), CampaignResults(r, m => new SoldierBattleResult { Alive = true }), victory: false, secondaryCompleted: false);
            Assert(!lost.Victory && r.Stage == 0 && r.Alarm == 1, "Defeat keeps the stage and strengthens the enemy");
            Assert(CampaignModel.BuildBattle(r, CampaignFirst(r)).EnemyCount == original.EnemyCount - CampaignModel.Stages[0].EnemyEase - (CampaignModel.TeamSize - CampaignModel.DeployedCount(r)) + 1, "One more enemy after a defeat");
            CampaignModel.FinishBattle(r, CampaignFirst(r), CampaignResults(r, m => new SoldierBattleResult { Alive = true, Kills = 1 }), victory: false, secondaryCompleted: false);
            Assert(r.Alarm == 0, "A defeat that cost the enemy dearly wears him out");
            for (int i = 0; i < 4; i++) CampaignModel.FinishBattle(r, CampaignFirst(r), CampaignResults(r, m => new SoldierBattleResult { Alive = true, Kills = 1 }), victory: false, secondaryCompleted: false);
            Assert(r.Alarm == CampaignModel.MinAlarm && SquadCampaignModel.Deserialize(SquadCampaignModel.Serialize(r)).Alarm == CampaignModel.MinAlarm, "The enemy's weakness is limited and saved");
            for (int i = 0; i < 7; i++) CampaignModel.TakeRestDay(r);
            Assert(r.Alarm == CampaignModel.MaxAlarm, "The enemy's reserves are limited");

            int reserves = r.Reserves, reward = CampaignFirst(r).Reserves;
            CampaignModel.FinishBattle(r, CampaignFirst(r), CampaignResults(r), victory: true, secondaryCompleted: true);
            Assert(r.Stage == 1 && r.Alarm == 0 && r.Intel && reward > 0 && r.Reserves == reserves + reward, "Victory moves on and pays");
            Assert(CampaignModel.EnemyChange(r) == -1, "Documents mean one enemy fewer");

            CampaignOption sabotage = CampaignModel.CurrentStage(r).Options[1];
            CampaignModel.FinishBattle(r, sabotage, CampaignResults(r), victory: true, secondaryCompleted: false);
            Assert(CampaignModel.EnemyChange(r) == -2 && !r.Intel, "Sabotage weakens the next battles, old documents are spent");
            MissionDefinition defense = MissionCatalog.FindById("m02_house_defense");
            Assert(CampaignModel.BuildBattle(r, CampaignFirst(r)).EnemyCount == defense.EnemyCount - 2, "With several waves the change is halved");
            CampaignModel.FinishBattle(r, CampaignFirst(r), CampaignResults(r), victory: true, secondaryCompleted: false);
            Assert(CampaignModel.EnemyChange(r) == -2, "Still the second battle of the bonus");
            CampaignModel.FinishBattle(r, CampaignFirst(r), CampaignResults(r), victory: true, secondaryCompleted: false);
            Assert(CampaignModel.EnemyChange(r) == 0, "The bonus has ended");

            while (r.Outcome == CampaignOutcome.Running)
                CampaignModel.FinishBattle(r, CampaignFirst(r), CampaignResults(r), victory: true, secondaryCompleted: false);
            Assert(r.Outcome == CampaignOutcome.Won && r.CompletedMissions == CampaignModel.Stages.Length && CampaignModel.CurrentStage(r) == null, "The operation can be won");
        }

        private static void TestCampaignSoldierFates()
        {
            var r = CampaignModel.StartNew(null);
            List<SquadMemberRecord> team = CampaignModel.TeamInOrder(r);
            SquadMemberRecord dead = team[1], hurt = team[2], prisoner = team[3];
            foreach (SquadMemberRecord m in r.Members) m.Fatigue01 = 0.5f;
            SquadMemberRecord resting = r.Members.Find(m => !m.Deployed);

            List<SoldierBattleResult> results = CampaignResults(r, m => new SoldierBattleResult
            {
                Alive = m != dead,
                Captured = m == prisoner,
                Kills = m == dead ? 3 : 1,
                Severity = m == hurt ? 0.6f : 0.1f
            });
            int reserves = r.Reserves + CampaignFirst(r).Reserves;
            CampaignReport report = CampaignModel.FinishBattle(r, CampaignFirst(r), results, victory: true, secondaryCompleted: false);

            Assert(!r.Members.Contains(dead) && r.Fallen.Count == 1 && r.Fallen[0].Callsign == dead.Callsign && r.Fallen[0].Kills == 3 && r.TotalLosses == 1, "The fallen soldier is gone and remembered");
            Assert(r.Members.Contains(prisoner), "A prisoner is freed by victory");
            Assert(r.Members.Count == CampaignModel.SquadSize && r.Reserves == reserves - 1 && report.Recruits.Count == 1, "A recruit takes his place");
            Assert(r.Members[r.Members.Count - 1].Role == dead.Role && r.Members[r.Members.Count - 1].Callsign != dead.Callsign, "Same role, another man");
            Assert(hurt.WoundedDays > 0 && !hurt.Deployed && hurt.WoundsSurvived == 1, "The wounded soldier is out");
            Assert(resting.Fatigue01 < 0.1f && team[0].Fatigue01 > 0.6f, "Those who stayed home rest, those who fought get tired");
            Assert(report.Soldiers.Count == CampaignModel.TeamSize, "Everybody is in the report");

            int days = hurt.WoundedDays;
            CampaignModel.TakeRestDay(r);
            Assert(hurt.WoundedDays == days - 1, "A day brings him closer to return");

            // Defeat: the prisoner is lost.
            SquadMemberRecord taken = CampaignModel.TeamInOrder(r)[0];
            CampaignModel.FinishBattle(r, CampaignFirst(r), CampaignResults(r, m => new SoldierBattleResult { Alive = true, Captured = m == taken }), victory: false, secondaryCompleted: false);
            Assert(!r.Members.Contains(taken) && r.Fallen[1].Captured, "Defeat leaves prisoners behind");

            // Nobody left.
            int reliefs = 0;
            while (r.Outcome == CampaignOutcome.Running)
            {
                int left = r.ReliefsLeft;
                foreach (SquadMemberRecord m in r.Members) m.WoundedDays = 0;
                CampaignModel.PickTeam(r, rebuild: true);
                CampaignModel.FinishBattle(r, CampaignFirst(r), CampaignResults(r, m => new SoldierBattleResult { Alive = false }), victory: false, secondaryCompleted: false);
                if (r.ReliefsLeft == left) continue;
                reliefs++;
                Assert(r.Members.Count == CampaignModel.TeamSize, "Relief brings the squad back to a full team");
            }
            Assert(reliefs == CampaignModel.StartingReliefs, "Headquarters helps a limited number of times");
            Assert(r.Outcome == CampaignOutcome.Lost && r.Members.Count == 0 && r.Reserves == 0, "Without people the operation is lost");
        }

        private static void TestCampaignRecordChangesBattle()
        {
            var r = CampaignModel.StartNew(null);
            SquadMemberRecord m = r.Members.Find(x => x.Role == SquadCampaignModel.RoleAssault);
            SoldierCombatEffect fresh = CampaignModel.GetCombatEffect(r, m);
            Assert(Math.Abs(fresh.AimErrorMult - 1f) < 0.04f, $"A recruit is an ordinary soldier ({fresh.AimErrorMult:0.00})");

            m.Fatigue01 = 1f;
            SoldierCombatEffect tired = CampaignModel.GetCombatEffect(r, m);
            m.Fatigue01 = 0f;
            m.VeteranLevel = SquadCampaignModel.MaxLevel;
            SoldierCombatEffect veteran = CampaignModel.GetCombatEffect(r, m);
            m.VeteranLevel = 1;
            m.Morale01 = 0.2f;
            SoldierCombatEffect low = CampaignModel.GetCombatEffect(r, m);
            Assert(tired.AimErrorMult > fresh.AimErrorMult * 1.15f && tired.ReactionMult > fresh.ReactionMult, "Tired soldiers aim worse and react slower");
            Assert(veteran.AimErrorMult < fresh.AimErrorMult * 0.9f && veteran.BraveryAdd > fresh.BraveryAdd, "Veterans aim better and hold longer");
            Assert(low.StartMorale < fresh.StartMorale - 15f, "Low morale starts the battle low");

            Assert(SquadCampaignModel.ComputeVeteranLevel(64) == 1 && SquadCampaignModel.ComputeVeteranLevel(65) == 2 && SquadCampaignModel.ComputeVeteranLevel(99999) == 6, "Level borders");
            Assert(SquadCampaignModel.XpForNextLevel(1) == 65 && SquadCampaignModel.XpForNextLevel(6) == 0, "XP of the next level");
        }
    }
}
