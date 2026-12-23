using DummyWarMod.Simulation;

namespace DummyWarMod.Tests
{
    internal static partial class Program
    {
        private static void MissionPass()
        {
            Assert(MissionCatalog.All.Length == 14, "Mission pass must exercise all 14 scenarios");
            foreach (var def in MissionCatalog.All)
            {
                Assert(!string.IsNullOrEmpty(MissionTactics.ApproachRu(def.Number)), def.Id + " missing approach hint");
                var input = new MissionTickInput
                {
                    Dt = 1f, AliveAllies = def.AllyCount, AliveEnemies = def.EnemyCount,
                    AliveHostages = def.HostageCount, AliveWoundedVips = def.WoundedVipCount,
                    HvtAlive = true, Zone0Owner = -1, Zone1Owner = -1, Zone2Owner = -1,
                    ApproachReached = true
                };
                var direct = MissionModel.CreateInitialState(def);
                var flank = direct;
                for (int i = 0; i < 5; i++)
                {
                    input.Flanking = false;
                    direct = MissionModel.Step(def, direct, input);
                    input.Flanking = true;
                    flank = MissionModel.Step(def, flank, input);
                }
                Assert(direct.Response == MissionResponse.Reinforce && flank.Response == MissionResponse.Intercept,
                    def.Id + " routes must draw distinct orders");
                Assert(MissionModel.Step(def, direct, input).Response == MissionResponse.Reinforce,
                    def.Id + " route jitter must not churn orders");

                var loss = input;
                switch (def.ObjectiveKind)
                {
                    case MissionObjectiveKind.AssaultAndHold:
                        input.AliveEnemies = 0;
                        for (int i = 0; i < 35; i++) flank = MissionModel.Step(def, flank, input);
                        Assert(flank.Status == MissionStatus.Active && flank.HoldProgressSec == 0f, def.Id + " empty zone captured");
                        input.AlliesInPrimaryZone = 2;
                        loss.AliveAllies = 0;
                        break;
                    case MissionObjectiveKind.WaveDefense:
                        input.AliveEnemies = 0;
                        input.AlliesInPrimaryZone = 1;
                        loss.EnemiesInPrimaryZone = 2;
                        break;
                    case MissionObjectiveKind.HostageRescue:
                        input.AliveEnemies = 0;
                        loss.DeadHostages = def.MaxCivilianLosses;
                        loss.AliveHostages -= loss.DeadHostages;
                        break;
                    case MissionObjectiveKind.HvtElimination:
                    case MissionObjectiveKind.DemolitionRaid:
                        if (def.ObjectiveKind == MissionObjectiveKind.DemolitionRaid)
                        {
                            input.TargetsDestroyed = 1;
                            flank = MissionModel.Step(def, flank, input);
                            Assert(!flank.PrimaryComplete && flank.Response == MissionResponse.GuardLastTarget, def.Id + " last objective not defended");
                            input.TargetsDestroyed = def.DemolitionTargets;
                        }
                        else input.HvtCaptured = true;
                        input.AliveEnemies = 0;
                        for (int i = 0; i < 20; i++) flank = MissionModel.Step(def, flank, input);
                        Assert(flank.Status == MissionStatus.Active && flank.Response == MissionResponse.CutOff, def.Id + " extraction skipped");
                        input.PlayerInExtractZone = true;
                        flank = MissionModel.Step(def, flank, input);
                        input.PlayerInExtractZone = false;
                        flank = MissionModel.Step(def, flank, input);
                        Assert(flank.HoldProgressSec == 0f, def.Id + " stale extraction timer");
                        input.AliveAllies = input.AlliesInExtractZone = 1;
                        input.AliveEnemies = 2;
                        loss.AliveAllies = 0;
                        direct = flank;
                        break;
                    case MissionObjectiveKind.AmbushCasevac:
                        input.AlliesInPrimaryZone = input.StabilizedVips = 1;
                        loss.AliveWoundedVips = 0;
                        break;
                    case MissionObjectiveKind.ThreeZoneDomination:
                        input.AliveEnemies = 0;
                        for (int i = 0; i < 15; i++) flank = MissionModel.Step(def, flank, input);
                        Assert(flank.Status == MissionStatus.Active, def.Id + " neutral sectors won battle");
                        input.Zone0Owner = input.Zone1Owner = 0;
                        loss.Zone1Owner = loss.Zone2Owner = 1;
                        break;
                }

                int waves = 0;
                for (int i = 0; i < 90; i++)
                {
                    flank = MissionModel.Step(def, flank, input);
                    if (flank.SpawnWaveRequested) waves++;
                    direct = MissionModel.Step(def, direct, loss);
                }
                Assert(flank.Status == MissionStatus.Victory && flank.PrimaryComplete && !string.IsNullOrEmpty(flank.ResultReasonRu), def.Id + " missing victory");
                Assert(direct.Status == MissionStatus.Defeat && !string.IsNullOrEmpty(direct.ResultReasonRu), def.Id + " missing defeat");
                Assert(waves == def.TotalWaves - 1, def.Id + " wrong number of reinforcement requests");
                Assert(MissionModel.Step(def, flank, loss).Status == MissionStatus.Victory &&
                    MissionModel.Step(def, direct, input).Status == MissionStatus.Defeat, def.Id + " terminal state changed");
            }
        }
    }
}
