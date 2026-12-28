using System;
using System.Collections;

namespace DummyWarMod.Simulation
{
    internal enum MissionSceneChange { Ignore, ResetKeepPending, ResetClearPending }

    /// <summary>One owner for frame-by-frame placement: combat cannot start until that owner finishes.</summary>
    internal sealed class MissionPlacement
    {
        private enum Phase { Idle, Preparing, Ready, Combat }
        private Phase phase;
        private int generation;

        public bool IsPreparing => phase == Phase.Preparing;
        public bool IsAwaitingStart => IsPreparing || phase == Phase.Ready;
        public bool InCombat => phase == Phase.Combat;

        public static MissionSceneChange SceneChange(bool replacesScene, string sceneName)
        {
            if (!replacesScene) return MissionSceneChange.Ignore;
            return sceneName == "CombatZone" || sceneName.IndexOf("Load", StringComparison.OrdinalIgnoreCase) >= 0
                ? MissionSceneChange.ResetKeepPending
                : MissionSceneChange.ResetClearPending;
        }

        public int Begin()
        {
            phase = Phase.Preparing;
            return ++generation;
        }

        public void Cancel()
        {
            ++generation;
            phase = Phase.Idle;
        }

        public void Ready(int owner)
        {
            if (owner == generation && IsPreparing) phase = Phase.Ready;
        }

        public bool TryStartCombat()
        {
            if (phase != Phase.Ready) return false;
            phase = Phase.Combat;
            return true;
        }

        // Unity schedules yielded IEnumerators independently. Check ownership before every
        // resumed step, including nested field cleanup and staggered spawn, not just their caller.
        public IEnumerator Guard(int owner, IEnumerator work)
        {
            try
            {
                while (owner == generation && work.MoveNext())
                {
                    object step = work.Current;
                    yield return step is IEnumerator nested ? Guard(owner, nested) : step;
                }
            }
            finally { (work as IDisposable)?.Dispose(); }
        }
    }
}
