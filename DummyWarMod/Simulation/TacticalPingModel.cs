using System;

namespace DummyWarMod.Simulation
{
    public enum TacticalPingKind
    {
        MoveRally = 0,
        EnemyContact = 1,
        ArmorThreat = 2,
        MedicNeeded = 3
    }

    public struct TacticalPingEval
    {
        public float RemainingSec;
        public float Alpha01;
        public bool Expired;
    }

    /// <summary>
    /// Pure simulation model for Squad 3D Tactical Pings ([F5] / [MMB]):
    /// - Context-aware classification (Enemy, Armor, Medic, Move/Rally)
    /// - Lifecycle fade-out and concise Russian HUD/radio callout labels
    /// </summary>
    public static class TacticalPingModel
    {
        public const float DefaultLifetimeSec = 18f;
        public const float MaxPingRangeMeters = 220f;
        public const float ContextSnapRadiusM = 3.8f;

        public static TacticalPingKind ClassifyPingTarget(
            bool nearEnemyVehicle,
            bool nearEnemySoldier,
            bool nearWoundedFriendly)
        {
            if (nearEnemyVehicle) return TacticalPingKind.ArmorThreat;
            if (nearEnemySoldier) return TacticalPingKind.EnemyContact;
            if (nearWoundedFriendly) return TacticalPingKind.MedicNeeded;
            return TacticalPingKind.MoveRally;
        }

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        public static TacticalPingEval StepPing(float remainingSec, float dt)
        {
            if (!IsFinite(remainingSec) || remainingSec <= 0f)
            {
                return new TacticalPingEval { RemainingSec = 0f, Alpha01 = 0f, Expired = true };
            }
            if (float.IsPositiveInfinity(dt))
            {
                return new TacticalPingEval { RemainingSec = 0f, Alpha01 = 0f, Expired = true };
            }
            if (!IsFinite(dt) || dt < 0f) dt = 0f;
            float rem = remainingSec - dt;
            if (!IsFinite(rem) || rem <= 0f)
            {
                return new TacticalPingEval { RemainingSec = 0f, Alpha01 = 0f, Expired = true };
            }
            float alpha = rem < 3.0f ? (rem / 3.0f) : 1f;
            if (!IsFinite(alpha) || alpha < 0f) alpha = 0f;
            else if (alpha > 1f) alpha = 1f;
            return new TacticalPingEval
            {
                RemainingSec = rem,
                Alpha01 = alpha,
                Expired = false
            };
        }

        public static string GetShortTag(TacticalPingKind kind)
        {
            switch (kind)
            {
                case TacticalPingKind.EnemyContact: return "ВРАГ";
                case TacticalPingKind.ArmorThreat: return "БРОНЯ";
                case TacticalPingKind.MedicNeeded: return "МЕДИК";
                default: return "ТОЧКА";
            }
        }
    }
}
