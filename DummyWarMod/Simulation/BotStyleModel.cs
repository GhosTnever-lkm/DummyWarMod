using System;

namespace DummyWarMod.Simulation
{
    /// <summary>How one particular man moves and fights: multipliers over the game's common settings, plus his own habits.</summary>
    public struct BotStyle
    {
        public float Pace;            // walking and running tempo
        public float Stoop;           // extra crouch while moving or waiting (negative: walks tall)
        public float Peek;            // time between looks out of cover
        public float BurstPause;      // trigger discipline
        public float AimSettle;       // how long he steadies the sight
        public float Reaction;
        public float Spread;          // aim error
        public float EngageRange;     // distance at which he takes a fight
        public float StayInCover;     // before changing position
        public float FlankChance;
        public float SearchTime;      // how stubbornly he looks for a lost enemy
        public float Space;           // distance kept from comrades
        public float ListenEverySec;  // halts to look and listen (0: never)
        public float ListenForSec;
        public float GlanceDeg;       // how far he turns to check the flanks while halted
    }

    public static class BotStyleModel
    {
        private static float Roll(int seed, uint salt)
        {
            uint h = (uint)seed * 2654435761u ^ salt * 2246822519u;
            h ^= h >> 15; h *= 2246822519u; h ^= h >> 13; h *= 3266489917u; h ^= h >> 16;
            return (h & 0xFFFF) / 65535f;
        }

        /// <summary>Archetype gives the direction, traits the degree, the seed the personal quirk: no two men are equal.</summary>
        public static BotStyle Create(int seed, in BotTraits t)
        {
            float bold = SimMath.Clamp((SimMath.Sanitize(t.Aggression) + SimMath.Sanitize(t.Courage) - SimMath.Sanitize(t.Caution) - SimMath.Sanitize(t.SelfPreservation)) * 0.5f, -1f, 1f);
            float calm = SimMath.Clamp(SimMath.Sanitize(t.Discipline) - 0.6f, -0.4f, 0.4f) / 0.4f;
            var s = new BotStyle
            {
                Pace = 1f + 0.13f * bold,
                Stoop = -0.10f * bold,
                Peek = 1f - 0.40f * bold,
                BurstPause = 1f - 0.30f * bold + 0.15f * calm,
                AimSettle = 1f + 0.22f * calm - 0.18f * bold,
                Reaction = 1f - 0.12f * calm,
                Spread = 1f - 0.12f * calm,
                EngageRange = 1f - 0.12f * bold,
                StayInCover = 1f - 0.45f * bold,
                FlankChance = 0.40f + 0.30f * bold,
                SearchTime = 1f + 0.55f * bold,
                Space = 1f + 0.18f * calm,
                ListenEverySec = bold < 0.35f ? 15f + 10f * bold : 0f,
                ListenForSec = 0.9f - 0.7f * bold,
                GlanceDeg = 40f
            };
            switch (t.Archetype)
            {
                case BotArchetype.Cautious: s.ListenEverySec = 9f; s.ListenForSec = 1.8f; s.Stoop += 0.14f; s.GlanceDeg = 70f; s.EngageRange *= 1.12f; break;
                case BotArchetype.Aggressive: s.ListenEverySec = 0f; s.Peek *= 0.75f; s.EngageRange *= 0.80f; s.StayInCover *= 0.7f; s.FlankChance += 0.15f; break;
                case BotArchetype.Stoic: s.BurstPause *= 1.35f; s.AimSettle *= 1.15f; s.Spread *= 0.80f; s.EngageRange *= 1.22f; s.StayInCover *= 1.3f; break;
                case BotArchetype.Rookie: s.Reaction *= 1.35f; s.Spread *= 1.35f; s.BurstPause *= 0.55f; s.Space *= 0.62f; s.ListenEverySec = 7f; s.ListenForSec = 1.1f; s.GlanceDeg = 85f; break;
                case BotArchetype.Vengeful: s.SearchTime *= 1.9f; s.EngageRange *= 0.85f; s.ListenEverySec = 0f; break;
                case BotArchetype.Coward: s.Peek *= 1.7f; s.StayInCover *= 1.9f; s.Stoop += 0.22f; s.Pace *= 0.92f; s.FlankChance = 0.05f; s.SearchTime *= 0.45f; s.ListenEverySec = 8f; s.ListenForSec = 2.3f; break;
                case BotArchetype.Fanatic: s.ListenEverySec = 0f; s.Pace *= 1.07f; s.Peek *= 0.6f; s.EngageRange *= 0.66f; s.StayInCover *= 0.45f; s.BurstPause *= 0.6f; s.Spread *= 1.15f; break;
                case BotArchetype.Deceiver: s.FlankChance = 0.90f; s.Pace *= 0.96f; s.Stoop += 0.12f; s.EngageRange *= 0.78f; s.Space *= 1.6f; s.ListenEverySec = 12f; s.ListenForSec = 1.5f; break;
                case BotArchetype.MedicHeart: s.Space *= 0.8f; s.FlankChance = 0.12f; s.SearchTime *= 0.7f; break;
            }
            // Personal quirks, wide enough to be noticed between two men of the same temper.
            float Q(uint salt, float w) => 1f + (Roll(seed, salt) * 2f - 1f) * w;
            s.Pace = SimMath.Clamp(s.Pace * Q(1, 0.07f), 0.80f, 1.20f);
            s.Stoop = SimMath.Clamp(s.Stoop + (Roll(seed, 2) - 0.5f) * 0.16f, -0.20f, 0.42f);
            s.Peek = SimMath.Clamp(s.Peek * Q(3, 0.25f), 0.35f, 2.6f);
            s.BurstPause = SimMath.Clamp(s.BurstPause * Q(4, 0.25f), 0.40f, 2.2f);
            s.AimSettle = SimMath.Clamp(s.AimSettle * Q(5, 0.15f), 0.6f, 1.7f);
            s.Reaction = SimMath.Clamp(s.Reaction * Q(6, 0.15f), 0.75f, 1.8f);
            s.Spread = SimMath.Clamp(s.Spread * Q(7, 0.12f), 0.70f, 1.6f);
            s.EngageRange = SimMath.Clamp(s.EngageRange * Q(8, 0.12f), 0.55f, 1.45f);
            s.StayInCover = SimMath.Clamp(s.StayInCover * Q(9, 0.30f), 0.35f, 3f);
            s.FlankChance = SimMath.Clamp(s.FlankChance + (Roll(seed, 10) - 0.5f) * 0.2f, 0.02f, 0.95f);
            s.SearchTime = SimMath.Clamp(s.SearchTime * Q(11, 0.25f), 0.35f, 2.6f);
            s.Space = SimMath.Clamp(s.Space * Q(12, 0.2f), 0.6f, 2f);
            if (s.ListenEverySec > 0f)
            {
                s.ListenEverySec *= Q(13, 0.35f);
                s.ListenForSec = SimMath.Clamp(s.ListenForSec * Q(14, 0.3f), 0.4f, 3f);
            }
            return s;
        }
    }
}
