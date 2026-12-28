using DummyWarMod.Simulation;

namespace DummyWarMod.Tests
{
    internal static partial class Program
    {
        private static void TestCampaignDefenseProgress()
        {
            MissionDefinition def = MissionCatalog.FindById("m02_house_defense").Clone();
            def.IsCampaign = true;
            // A surviving opponent outside the objective cannot stall an otherwise completed wave.
            var state = MissionModel.CreateInitialState(def);
            var input = new MissionTickInput { Dt = 1f, AliveAllies = 6, AliveEnemies = 1, AlliesInPrimaryZone = 2 };
            int newWaves = 0;
            for (int i = 0; i < 250 && state.Status == MissionStatus.Active; i++)
            {
                state = MissionModel.Step(def, state, in input);
                if (state.SpawnWaveRequested)
                {
                    newWaves++;
                    Assert(state.HoldProgressSec == 0f, "The next wave starts with a new hold timer");
                }
            }
            Assert(state.Status == MissionStatus.Victory && newWaves == 2, "Controlling the objective completes all three campaign waves");

            state = MissionModel.CreateInitialState(def);
            input.EnemiesInPrimaryZone = 1;
            for (int i = 0; i < 90; i++) state = MissionModel.Step(def, state, in input);
            Assert(state.Status == MissionStatus.Active && state.CurrentWave == 1 && state.HoldProgressSec == 0f,
                "Contested objective must not advance the hold timer");

            // Enemy control can still defeat the player before a wave completes.
            input.AlliesInPrimaryZone = 0;
            for (int i = 0; i < 30 && state.Status == MissionStatus.Active; i++) state = MissionModel.Step(def, state, in input);
            Assert(state.Status == MissionStatus.Defeat, "Losing the objective still loses the mission");

            state = MissionModel.CreateInitialState(def);
            input.EnemiesInPrimaryZone = 0;
            input.AlliesInPrimaryZone = 1;
            input.AliveAllies = 5;
            input.AliveEnemies = 0;
            for (int i = 0; i < 5; i++) state = MissionModel.Step(def, state, in input);
            Assert(state.NextWaveCountdownSec > 0f, "Eliminating the current wave starts the normal break");
            input.AliveEnemies = 1;
            for (int i = 0; i < 8; i++) state = MissionModel.Step(def, state, in input);
            Assert(state.CurrentWave == 2 && state.SpawnWaveRequested, "A returning opponent cannot freeze an already completed campaign wave");

            def.IsCampaign = false;
            state = MissionModel.CreateInitialState(def);
            for (int i = 0; i < 250; i++) state = MissionModel.Step(def, state, in input);
            Assert(state.Status == MissionStatus.Active && state.CurrentWave == 1 && state.HoldProgressSec == 0f,
                "Standalone defence still requires defeating the wave");

            Assert(MissionModel.CampaignDefenseReinforcements(6, 0) == 6 &&
                MissionModel.CampaignDefenseReinforcements(6, 2) == 4 &&
                MissionModel.CampaignDefenseReinforcements(6, 7) == 0,
                "Existing opponents must count toward the new wave budget");
        }
    }
}
