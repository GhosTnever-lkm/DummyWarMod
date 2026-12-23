using System;

namespace DummyWarMod.Simulation
{
    public struct GrenadeThrowInput
    {
        public float MatchElapsedSec;
        public float SoldierInitialHoldSec;
        public float TimeSinceOwnThrowSec;
        public float TimeSinceTeamThrowSec;
        public float TimeSinceSectorThrowSec;
        public bool FriendlyGrenadeInFlightNearTarget;
        public float TargetDist;
        public int EnemyCountAtTarget;
        public bool TargetInCoverOrBuilding;
        public float NearestFriendlyToTargetDist;
        public float NearestCivilianToTargetDist;
        public BotArchetype Archetype;
        public float Rng01;
        public int ConsecutiveBlockedChecks;
    }

    public struct GrenadeThrowDecision
    {
        public bool AllowThrow;
        public float NextCheckDelaySec;
        public string Reason;
    }

    public struct FlashbangImpactResult
    {
        public bool Affected;
        public float BlindDurationSec;
        public float AimPenaltyDeg;
        public float SuppressionShock;
        public float PlayerFlashAlpha;
        public bool TriggerHandShield;
    }

    /// <summary>
    /// Pure simulation model preventing early-match mass grenade spam.
    /// Enforces staggered match-start hold windows, squad/team/sector throw coordination,
    /// friendly & civilian blast safety, and tactical justification.
    /// </summary>
    public static class GrenadeDisciplineModel
    {
        public const float DefaultTeamCooldownSec = 7.5f;
        public const float DefaultSectorCooldownSec = 14.0f;
        public const float FlashbangMaxRadiusM = 10.5f;
        public const float MaxBlockedBackoffDelaySec = 14.0f;

        /// <summary>
        /// Scales repeated blocked grenade-check delays to prevent CQB/trench tick spam
        /// when allies, civilians, or tight walls repeatedly disallow a throw.
        /// </summary>
        public static float ComputeBlockedBackoffDelay(float baseDelaySec, int consecutiveBlockedChecks)
        {
            float safeBase = (float.IsNaN(baseDelaySec) || float.IsInfinity(baseDelaySec) || baseDelaySec <= 0f)
                ? 2.5f
                : (baseDelaySec > MaxBlockedBackoffDelaySec ? MaxBlockedBackoffDelaySec : baseDelaySec);
            if (consecutiveBlockedChecks <= 0)
                return SimMath.Clamp(safeBase, 1.5f, MaxBlockedBackoffDelaySec);

            int streak = consecutiveBlockedChecks > 6 ? 6 : consecutiveBlockedChecks;
            float mult = 1.0f + 0.35f * streak;
            return SimMath.Clamp(safeBase * mult, safeBase, MaxBlockedBackoffDelaySec);
        }

        /// <summary>
        /// Pure simulation evaluation of non-lethal flashbang ("Zarya-2") detonation impact.
        /// Respects line-of-sight wall occlusion, viewing angle (turning away softens flash),
        /// distance falloff, and NaN/Infinity safety. Produces zero lethal damage.
        /// </summary>
        public static FlashbangImpactResult EvaluateFlashbangImpact(float distMeters, float lookDot, bool hasLineOfSight)
        {
            if (!hasLineOfSight)
                return default;
            if (!(distMeters >= 0f && distMeters <= FlashbangMaxRadiusM) || float.IsInfinity(distMeters))
                return default;

            float safeLook = (float.IsNaN(lookDot) || float.IsInfinity(lookDot))
                ? 0f
                : SimMath.Clamp(lookDot, -1f, 1f);

            float distFactor = SimMath.Clamp01(1f - distMeters / FlashbangMaxRadiusM);
            float facing01 = SimMath.Clamp01((safeLook + 0.35f) / 0.90f);
            float facingMult = 0.44f + 0.56f * facing01;

            float intensity = SimMath.Clamp01((0.30f + 0.70f * distFactor) * facingMult);
            if (intensity < 0.14f)
                return default;

            return new FlashbangImpactResult
            {
                Affected = true,
                BlindDurationSec = SimMath.Clamp(1.6f + 3.4f * intensity, 1.6f, 5.0f),
                AimPenaltyDeg = SimMath.Clamp(4.0f + 7.5f * intensity, 4.0f, 11.5f),
                SuppressionShock = SimMath.Clamp(0.35f + 0.60f * intensity, 0.35f, 0.95f),
                PlayerFlashAlpha = SimMath.Clamp(0.45f + 0.55f * intensity, 0.45f, 1.0f),
                TriggerHandShield = intensity >= 0.42f
            };
        }

        /// <summary>
        /// Computes a staggered per-soldier initial hold time (seconds after match start)
        /// so bots NEVER throw grenades en masse in the opening seconds of a match.
        /// </summary>
        public static float ComputeInitialHoldSeconds(int soldierSeed, BotArchetype archetype)
        {
            uint h = (uint)(soldierSeed * 747796405 + 2891336453);
            h = ((h >> ((int)(h >> 28) + 4)) ^ h) * 277803737u;
            h = (h >> 22) ^ h;
            float u = (h & 0xFFFFu) / 65535f;

            float minHold = 16f;
            float maxHold = 34f;
            switch (archetype)
            {
                case BotArchetype.Aggressive:
                case BotArchetype.Fanatic:
                    minHold = 14f;
                    maxHold = 24f;
                    break;
                case BotArchetype.Cautious:
                case BotArchetype.Rookie:
                case BotArchetype.Coward:
                    minHold = 22f;
                    maxHold = 38f;
                    break;
            }
            return minHold + u * (maxHold - minHold);
        }

        public static GrenadeThrowDecision EvaluateThrow(in GrenadeThrowInput input)
        {
            // 1. Match-start hold: NEVER allow opening-second grenade volleys! (NaN-safe inverted comparisons)
            float holdUntil = (input.SoldierInitialHoldSec > 0f && !float.IsInfinity(input.SoldierInitialHoldSec))
                ? input.SoldierInitialHoldSec
                : 18f;
            if (!(input.MatchElapsedSec >= holdUntil))
            {
                float rem = (float.IsNaN(input.MatchElapsedSec) || float.IsInfinity(input.MatchElapsedSec)) ? holdUntil : (holdUntil - input.MatchElapsedSec);
                return new GrenadeThrowDecision
                {
                    AllowThrow = false,
                    NextCheckDelaySec = SimMath.Clamp(rem, 2f, 8f),
                    Reason = "match_start_hold"
                };
            }

            // 2. Personal cooldown
            if (!(input.TimeSinceOwnThrowSec >= 18f))
            {
                return new GrenadeThrowDecision
                {
                    AllowThrow = false,
                    NextCheckDelaySec = 4f,
                    Reason = "personal_cooldown"
                };
            }

            // 3. Squad / Team / Sector coordination (max 1 thrower at a time!)
            if (input.FriendlyGrenadeInFlightNearTarget)
            {
                return new GrenadeThrowDecision
                {
                    AllowThrow = false,
                    NextCheckDelaySec = 6f,
                    Reason = "grenade_already_in_flight"
                };
            }
            if (!(input.TimeSinceTeamThrowSec >= DefaultTeamCooldownSec))
            {
                return new GrenadeThrowDecision
                {
                    AllowThrow = false,
                    NextCheckDelaySec = 3.5f,
                    Reason = "team_grenade_cooldown"
                };
            }
            if (!(input.TimeSinceSectorThrowSec >= DefaultSectorCooldownSec))
            {
                return new GrenadeThrowDecision
                {
                    AllowThrow = false,
                    NextCheckDelaySec = 5.0f,
                    Reason = "sector_grenade_cooldown"
                };
            }

            // 4. Range & friendly/civilian blast safety (NaN fails safe -> blocked!)
            int blockedStreak = input.ConsecutiveBlockedChecks > 0 ? input.ConsecutiveBlockedChecks : 0;
            if (!(input.TargetDist >= 10.5f && input.TargetDist <= 29f))
            {
                return new GrenadeThrowDecision
                {
                    AllowThrow = false,
                    NextCheckDelaySec = ComputeBlockedBackoffDelay(2.5f, blockedStreak),
                    Reason = "bad_range"
                };
            }
            if (!(input.NearestFriendlyToTargetDist >= 12f))
            {
                return new GrenadeThrowDecision
                {
                    AllowThrow = false,
                    NextCheckDelaySec = ComputeBlockedBackoffDelay(3f, blockedStreak),
                    Reason = "friendly_danger_close"
                };
            }
            if (!(input.NearestCivilianToTargetDist >= 14f) && input.Archetype != BotArchetype.Fanatic)
            {
                return new GrenadeThrowDecision
                {
                    AllowThrow = false,
                    NextCheckDelaySec = ComputeBlockedBackoffDelay(4f, blockedStreak),
                    Reason = "civilian_danger_close"
                };
            }

            // 5. Tactical justification: require >=1 enemy AND (cluster of >=2 OR entrenched enemy in cover)
            if (input.EnemyCountAtTarget <= 0)
            {
                return new GrenadeThrowDecision
                {
                    AllowThrow = false,
                    NextCheckDelaySec = ComputeBlockedBackoffDelay(3.5f, blockedStreak),
                    Reason = "no_enemies_at_target"
                };
            }
            if (input.EnemyCountAtTarget < 2 && !input.TargetInCoverOrBuilding)
            {
                return new GrenadeThrowDecision
                {
                    AllowThrow = false,
                    NextCheckDelaySec = ComputeBlockedBackoffDelay(3.5f, blockedStreak),
                    Reason = "no_cluster_or_cover_target"
                };
            }

            // 6. Personality-weighted probability so throws stay deliberate, not spammy
            float chance = input.TargetInCoverOrBuilding ? 0.42f : 0.30f;
            if (input.EnemyCountAtTarget >= 3) chance += 0.14f;
            if (input.Archetype == BotArchetype.Aggressive || input.Archetype == BotArchetype.Fanatic) chance += 0.10f;
            else if (input.Archetype == BotArchetype.Cautious || input.Archetype == BotArchetype.Rookie) chance -= 0.12f;
            chance = SimMath.Clamp(chance, 0.10f, 0.60f);

            float safeRng = (float.IsNaN(input.Rng01) || float.IsInfinity(input.Rng01)) ? 1f : SimMath.Clamp01(input.Rng01);
            if (safeRng > chance)
            {
                return new GrenadeThrowDecision
                {
                    AllowThrow = false,
                    NextCheckDelaySec = 5.5f,
                    Reason = "held_grenade"
                };
            }

            return new GrenadeThrowDecision
            {
                AllowThrow = true,
                NextCheckDelaySec = 20f,
                Reason = "tactical_throw_approved"
            };
        }
    }
}
