using System.Collections;
using System.Collections.Generic;
using System.IO;
using CombatSandbox.Demo;
using DummyWarMod.Maps;
using DummyWarMod.Missions;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
using UnityEngine;

namespace DummyWarMod.TestLab
{
    /// <summary>Live check of the campaign: the chosen soldiers fight, and what happened to them is saved.</summary>
    public sealed partial class TestLabRunner
    {
        private readonly List<string> campaignShots = new List<string>();

        private static void CampaignCheck(bool ok, string what)
        {
            if (!ok) TestLabErrorListener.Record("campaign: " + what, false);
        }

        private IEnumerator SetupCampaignAudit()
        {
            SquadCampaignSystem campaign = SquadCampaignSystem.Instance;
            campaignShots.Clear();
            campaign.StartNewCampaign();
            SquadCampaignRoster r = campaign.Roster;
            SquadMemberRecord veteran = r.Members[1], tired = r.Members[2];
            veteran.ExperienceXp = 600;
            veteran.VeteranLevel = SquadCampaignModel.ComputeVeteranLevel(600);
            tired.Fatigue01 = 1f;
            r.Members[7].WoundedDays = 2;
            veteran.Deployed = tired.Deployed = true;
            yield return CampaignShot("campaign_1_orders.png", openMenu: true);
            yield return CampaignShot("campaign_1_squad.png", openMenu: true, clickButton: "CampaignDesk_1");
            yield return CampaignShot("campaign_1_journal.png", openMenu: true, clickButton: "CampaignDesk_2");

            CampaignOption option = CampaignModel.CurrentStage(r).Options[0];
            MissionDefinition def = campaign.PrepareBattle(option);
            yield return TestRoomBuilder.Instance.BuildArenaForTestLab(TestRoomBuilder.ToArenaKind(def.MapKind));
            CampaignCheck(TestRoomBuilder.NavMeshReady, "NavMesh failed to bake");
            yield return MissionDirector.Instance.StartCampaignMissionForTestLab(def);

            int allies = 0, enemies = 0;
            foreach (CombatBrain b in CombatBrain.All)
            {
                if (b == null || !b.Alive) continue;
                if (b.Team == 0) allies++; else enemies++;
            }
            CampaignCheck(allies == def.AllyCount && enemies == def.EnemyCount, $"spawned {allies}/{enemies}, expected {def.AllyCount}/{def.EnemyCount}");

            foreach (SquadMemberRecord m in CampaignModel.TeamInOrder(r))
            {
                CombatBrain found = null;
                foreach (CombatBrain b in CombatBrain.All)
                    if (b != null && b.Team == 0 && b.name == m.Callsign) found = b;
                CampaignCheck(found != null, m.Callsign + " is not on the field");
                if (found == null) continue;
                string weapon = found.Body.Rifle != null && found.Body.Rifle.Def != null ? found.Body.Rifle.Def.Id : "none";
                CampaignCheck(weapon == m.PreferredWeaponId, $"{m.Callsign} carries {weapon}, expected {m.PreferredWeaponId}");
                SoldierTacticalState st = TacticalCombatManager.Instance.GetState(found);
                BotTraits character = SquadCampaignSystem.CharacterOf(m);
                CampaignCheck(st.Traits.Archetype == character.Archetype, m.Callsign + " has somebody else's character");
                Plugin.Log.LogInfo($"[Campaign] {m.Callsign} {m.Role} lvl={m.VeteranLevel} fatigue={m.Fatigue01:0.00} duty={found.Duty} weapon={weapon} aimError={st.Skills.AimErrorMultiplier:0.00} reaction={st.Skills.ReactionDelaySec:0.00} morale={st.Morale.Morale:0}");
            }
        }

        /// <summary>Bots play the operation from start to end: shows how hard it is and that battles follow one another.</summary>
        private IEnumerator PlayWholeCampaign()
        {
            const int maxBattles = 14;
            const float maxBattleSec = 700f;
            SquadCampaignSystem campaign = SquadCampaignSystem.Instance;
            MissionDirector md = MissionDirector.Instance;
            campaign.StartNewCampaign();
            for (int battle = 1; battle <= maxBattles && campaign.Roster.Outcome == CampaignOutcome.Running; battle++)
            {
                while (CampaignModel.WhyCannotFightRu(campaign.Roster) != null) campaign.TakeRestDay();
                SquadCampaignRoster r = campaign.Roster;
                CampaignStage stage = CampaignModel.CurrentStage(r);
                MissionDefinition def = campaign.PrepareBattle(stage.Options[battle % stage.Options.Length]);

                yield return MissionDirector.ClearField(BattleDirector.Instance);
                yield return TestRoomBuilder.Instance.BuildArenaForTestLab(TestRoomBuilder.ToArenaKind(def.MapKind));
                yield return MissionDirector.Instance.StartCampaignMissionForTestLab(def);
                Time.timeScale = TestLabConfig.TimeScale;
                float started = Time.time;
                while (md.State.Status == MissionStatus.Active && Time.time - started < maxBattleSec) yield return null;
                Time.timeScale = 1f;
                bool tooLong = md.State.Status == MissionStatus.Active;
                if (tooLong) md.RetreatFromCampaign();

                int killed = 0, wounded = 0, squadKills = 0, enemiesDown = 0;
                foreach (CombatBrain b in CombatBrain.All)
                    if (b != null && b.Team != 0 && !b.Alive) enemiesDown++;
                foreach (SoldierReport s in campaign.LastReport.Soldiers)
                {
                    squadKills += s.Kills;
                    if (s.Fate == SoldierFate.Killed || s.Fate == SoldierFate.Captured) killed++;
                    else if (s.Fate == SoldierFate.Wounded) wounded++;
                }
                RunLog($"[CampaignRun] {battle}. {def.Id} {def.AllyCount}v{def.EnemyCount} {(campaign.LastReport.Victory ? "WIN" : (tooLong ? "TIMEOUT" : "LOSS"))} {Time.time - started:0}s lost={killed} wounded={wounded} squadKills={squadKills} enemiesDown={enemiesDown} wave={md.State.CurrentWave} | day={r.Day} stage={r.Stage} squad={r.Members.Count} reserves={r.Reserves} alarm={r.Alarm} reliefs={r.ReliefsLeft} {md.State.ResultReasonRu}");
            }
            RunLog($"[CampaignRun] outcome={campaign.Roster.Outcome} stage={campaign.Roster.Stage} losses={campaign.Roster.TotalLosses}");
        }

        /// <summary>Another copy of the game overwrites the common log, so long runs also keep their own file.</summary>
        private static void RunLog(string line)
        {
            Plugin.Log.LogInfo(line);
            Directory.CreateDirectory(TestLabConfig.OutputDir);
            File.AppendAllText(Path.Combine(TestLabConfig.OutputDir, "run_log.txt"), line + "\n");
        }

        /// <summary>Bots defend every map where a zone has to be held; the campaign defence is fought three times.</summary>
        private IEnumerator PlayDefences()
        {
            const float maxBattleSec = 700f;
            MissionDirector md = MissionDirector.Instance;
            SquadCampaignSystem campaign = SquadCampaignSystem.Instance;
            string[] ids = { "m02_house_defense", "m02_house_defense", "m02_house_defense", "m10_last_stand", "m14_checkpoint_defense" };
            for (int n = 0; n < ids.Length; n++)
            {
                MissionDefinition def = MissionCatalog.FindById(ids[n]);
                yield return MissionDirector.ClearField(BattleDirector.Instance);
                yield return TestRoomBuilder.Instance.BuildArenaForTestLab(TestRoomBuilder.ToArenaKind(def.MapKind));
                if (n < 3)
                {
                    campaign.StartNewCampaign();
                    campaign.Roster.Stage = 2;
                    def = campaign.PrepareBattle(CampaignModel.CurrentStage(campaign.Roster).Options[0]);
                    yield return md.StartCampaignMissionForTestLab(def);
                }
                else yield return md.StartMissionForTestLab(ids[n]);

                Time.timeScale = TestLabConfig.TimeScale;
                float started = Time.time, nextLook = 0f;
                while (md.State.Status == MissionStatus.Active && Time.time - started < maxBattleSec)
                {
                    if (Time.time >= nextLook)
                    {
                        nextLook = Time.time + 40f;
                        var line = new System.Text.StringBuilder();
                        foreach (CombatBrain b in CombatBrain.All)
                        {
                            if (b == null || !b.Alive) continue;
                            Vector3 p = TacticalCombatManager.SafePos(b) - TestRoomBuilder.RoomOrigin;
                            line.Append($" {(b.Team == 0 ? "A" : "E")}:{b.Current}({p.x:0},{p.y:0.0},{p.z:0})");
                        }
                        RunLog($"[DefenceRun] {n + 1} t={Time.time - started:0} wave={md.State.CurrentWave} hold={md.State.EnemyHoldSec:0}{line}");
                    }
                    yield return null;
                }
                Time.timeScale = 1f;
                bool won = md.State.Status == MissionStatus.Victory, tooLong = md.State.Status == MissionStatus.Active;
                int left = 0;
                foreach (CombatBrain b in CombatBrain.All)
                    if (b != null && b.Team == 0 && b.Alive) left++;
                RunLog($"[DefenceRun] {n + 1}. {def.Id} {def.AllyCount}v{def.EnemyCount} {(won ? "WIN" : (tooLong ? "TIMEOUT" : "LOSS"))} {Time.time - started:0}s wave={md.State.CurrentWave} alive={left} {md.State.ResultReasonRu}");
                if (tooLong && def.IsCampaign) md.RetreatFromCampaign();
            }
        }

        private IEnumerator FinishCampaignAudit(ScenarioReport report)
        {
            SquadCampaignSystem campaign = SquadCampaignSystem.Instance;
            MissionDirector md = MissionDirector.Instance;
            bool endedByItself = md.State.Status != MissionStatus.Active;
            // The battle cannot be replayed.
            md.ResetCurrentMissionToSetup();
            yield return null;
            CampaignCheck(!md.IsAwaitingStart, "a started battle was reset");
            if (!endedByItself) md.RetreatFromCampaign();

            CampaignReport result = campaign.LastReport;
            CampaignCheck(result != null, "no result after the battle");
            if (result == null) yield break;
            CampaignCheck(result.Soldiers.Count == CampaignModel.TeamSize, $"result covers {result.Soldiers.Count} soldiers");
            foreach (SoldierReport s in result.Soldiers)
                Plugin.Log.LogInfo($"[Campaign] result {s.Callsign}: {s.Fate} kills={s.Kills} xp=+{s.XpGained} level={s.LevelUp} wounded={s.WoundedDays}d");
            Plugin.Log.LogInfo($"[Campaign] {(endedByItself ? "finished" : "retreated")} victory={result.Victory} day={campaign.Roster.Day} stage={campaign.Roster.Stage} squad={campaign.Roster.Members.Count} reserves={campaign.Roster.Reserves} | {result.ConsequenceRu}");

            string before = SquadCampaignModel.Serialize(campaign.Roster);
            campaign.Load();
            CampaignCheck(SquadCampaignModel.Serialize(campaign.Roster) == before, "the save file differs from the squad in memory");
            CheckCampaignBackupRecovery(campaign, before);

            yield return CampaignShot("campaign_2_result.png", openMenu: false);
            md.DismissResultCard();
            yield return CampaignShot("campaign_3_after.png", openMenu: true);
            yield return CheckCampaignPlacementAndVictory(campaign, md);
            report.Screenshots.AddRange(campaignShots);
        }

        /// <summary>Exercise real save replacement and backup fallback only in the isolated test slot.</summary>
        private static void CheckCampaignBackupRecovery(SquadCampaignSystem campaign, string expected)
        {
            if (!TestLabConfig.AutoRunEnabled) return;
            string primary = Path.Combine(BepInEx.Paths.ConfigPath, "DummyWarMod_Squad.testlab.json");
            // Two identical saves give us a known-good previous generation.
            campaign.Save();
            campaign.Save();
            string backup = primary + ".bak";
            bool haveBackup = File.Exists(primary) && File.Exists(backup);
            CampaignCheck(haveBackup, "the campaign save did not create a backup");
            if (!haveBackup) return;

            string held = primary + ".qa-" + System.Guid.NewGuid().ToString("N");
            File.Move(primary, held);
            try
            {
                campaign.Load();
                CampaignCheck(SquadCampaignModel.Serialize(campaign.Roster) == expected, "backup did not restore the campaign");
                campaign.Save();
                CampaignCheck(File.Exists(primary) && SquadCampaignModel.Serialize(SquadCampaignModel.Deserialize(File.ReadAllText(primary))) == expected,
                    "recovered save did not restore the primary");
            }
            finally
            {
                // Preserve the original test save even if the recovery check fails.
                if (File.Exists(primary)) File.Replace(held, primary, null);
                else File.Move(held, primary);
                campaign.Load();
            }
        }

        /// <summary>Cancelling before START costs nothing; a victory opens a stage with a choice.</summary>
        private IEnumerator CheckCampaignPlacementAndVictory(SquadCampaignSystem campaign, MissionDirector md)
        {
            while (CampaignModel.WhyCannotFightRu(campaign.Roster) != null) campaign.TakeRestDay();
            string before = SquadCampaignModel.Serialize(campaign.Roster);
            for (int attempt = 0; attempt < 2; attempt++)
            {
                MissionDefinition def = campaign.PrepareBattle(CampaignModel.CurrentStage(campaign.Roster).Options[0]);
                yield return MissionDirector.ClearField(BattleDirector.Instance);
                yield return md.StartCampaignMissionForTestLab(def, startImmediately: false);
                CampaignCheck(md.IsAwaitingStart, "the battle did not wait for START");
                if (attempt > 0) break;
                yield return CampaignShot("campaign_4_placement.png", openMenu: false);
                yield return CampaignShot("campaign_5_cancel.png", openMenu: true);
                MissionDirector.StopActiveMission();
                yield return null;
                CampaignCheck(!md.IsMissionActive, "the cancelled battle is still active");
                CampaignCheck(SquadCampaignModel.Serialize(campaign.Roster) == before, "cancelling before START changed the squad");
            }
            md.BeginMissionCombat(false);
            yield return CampaignShot("campaign_6_retreat.png", openMenu: true);
            yield return CampaignShot("campaign_6_confirm.png", openMenu: true, clickButton: "Btn_Отступить", cancelButton: "Btn_Продолжить бой");
            CampaignCheck(md.State.Status == MissionStatus.Active, "opening and cancelling retreat changed mission state");
            int stage = campaign.Roster.Stage;
            md.WinCampaignBattleForTestLab();
            CampaignCheck(campaign.LastReport.Victory && campaign.Roster.Stage == stage + 1, "victory did not open the next stage");
            yield return CampaignShot("campaign_7_victory.png", openMenu: false);
            md.DismissResultCard();
            yield return CampaignShot("campaign_8_choice.png", openMenu: true);
        }

        private static bool ClickCampaignButton(string objectName)
        {
            UI.ModUI ui = UI.ModUI.Instance;
            if (ui == null) return false;
            foreach (UnityEngine.UI.Button button in ui.GetComponentsInChildren<UnityEngine.UI.Button>(true))
            {
                if (button == null || !button.gameObject.activeInHierarchy || !button.interactable || button.gameObject.name != objectName) continue;
                button.onClick.Invoke();
                return true;
            }
            return false;
        }

        private IEnumerator CampaignShot(string file, bool openMenu, string clickButton = null, string cancelButton = null)
        {
            if (TestLabConfig.IsHeadless || !TestLabConfig.CaptureScreenshots || UI.ModUI.Instance == null) yield break;
            if (openMenu) UI.ModUI.Instance.OpenCampaign();
            if (clickButton != null)
            {
                yield return null;
                CampaignCheck(ClickCampaignButton(clickButton), "button unavailable: " + clickButton);
            }
            float until = Time.realtimeSinceStartup + 1.2f;
            while (Time.realtimeSinceStartup < until) yield return null;
            yield return new WaitForEndOfFrame();
            string dir = Path.Combine(TestLabConfig.OutputDir, "screenshots");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, file);
            if (PngWriter.CaptureBackbufferToPng(path, out _, out _)) campaignShots.Add(path);
            if (cancelButton != null)
                CampaignCheck(ClickCampaignButton(cancelButton), "button unavailable: " + cancelButton);
            if (openMenu) UI.ModUI.Instance.CloseMenu();
        }
    }
}
