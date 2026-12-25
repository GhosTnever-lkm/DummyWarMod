using System;
using System.Collections.Generic;

namespace DummyWarMod.Simulation
{
    /// <summary>One defender as the garrison rule sees him.</summary>
    public struct GarrisonSoldier
    {
        public bool GuardsZone;
        /// <summary>Can fight and is free to be moved: not down, not taken, not the player, not on a player's order.</summary>
        public bool Available;
        public float DistanceM;
    }

    /// <summary>
    /// A defended zone is lost when nobody of ours stands in it, so part of the squad always belongs to the zone itself
    /// and the rest hold their own posts. When a guard falls, the nearest free man takes his place.
    /// </summary>
    public static class ZoneGarrisonModel
    {
        public const int FullGuard = 3;
        /// <summary>How far a man may go from his own post for cover.</summary>
        public const float PostRadiusM = 4f;

        public static int GuardsNeeded(int defenders) => defenders <= 0 ? 0 : Math.Min(FullGuard, (defenders + 1) / 2);

        /// <summary>Guards keep inside the capture radius with a margin.</summary>
        public static float GuardRadius(float captureRadiusM) => Math.Max(2f, captureRadiusM - 2f);

        /// <summary>Seconds without a single attacker after which the wave counts as beaten.</summary>
        public const float BrokenWaveSec = 12f;

        /// <summary>
        /// An assault is over when only a medic waiting outside or men who cannot get up are left. They never attack,
        /// so waiting for them would stop the battle until somebody walks out and finds them.
        /// </summary>
        public static bool IsWaveBroken(int attackers, float dt, ref float quietSec)
        {
            quietSec = attackers > 0 ? 0f : quietSec + Math.Max(0f, dt);
            return quietSec >= BrokenWaveSec;
        }

        /// <summary>Index of the man to send into the zone now, or -1 when the guard is complete or nobody is free.</summary>
        public static int PickReplacement(IReadOnlyList<GarrisonSoldier> squad)
        {
            int guards = 0, able = 0, best = -1;
            for (int i = 0; i < squad.Count; i++)
            {
                GarrisonSoldier s = squad[i];
                if (!s.Available) continue;
                able++;
                if (s.GuardsZone) { guards++; continue; }
                if (best < 0 || s.DistanceM < squad[best].DistanceM) best = i;
            }
            return guards < GuardsNeeded(able) ? best : -1;
        }
    }
}
