using System;

namespace DummyWarMod.Simulation
{
    public enum SuppressionPosture
    {
        Normal = 0,
        Crouch = 1,
        PinnedProne = 2
    }

    public struct SuppressionSnapshot
    {
        public float Level;              // 0..1
        public float FlinchTimer;        // Brief involuntary flinch on sudden close snap/blast
        public float PinnedSeconds;      // Cumulative time spent heavily pinned (>0.7)
        public SuppressionPosture Posture;
        public float AccuracyPenaltyDeg; // Additional spread in degrees
        public float PeekDelayMultiplier;// Slows peeking out of cover
        public float SpeedMultiplier;    // Movement speed modifier when suppressed in open
        public bool WantsImmediateCover;
    }

    /// <summary>
    /// Pure simulation model for realistic combat suppression:
    /// Soldiers fear incoming fire, flinch, crouch behind cover, and drop prone when pinned.
    /// </summary>
    public sealed class SuppressionModel
    {
        public float Level { get; private set; }
        public float FlinchTimer { get; private set; }
        public float TimeSinceLastIncoming { get; private set; } = 99f;
        public float PinnedSeconds { get; private set; }
        public float BurstAccumulator { get; private set; }

        public void Reset()
        {
            Level = 0f;
            FlinchTimer = 0f;
            TimeSinceLastIncoming = 99f;
            PinnedSeconds = 0f;
            BurstAccumulator = 0f;
        }

        public void SyncExternalLevel(float vanillaSuppression)
        {
            if (vanillaSuppression > Level)
            {
                Level = SimMath.Clamp01(vanillaSuppression);
            }
        }

        /// <summary>
        /// Called when an enemy bullet passes near the soldier (within ~6m).
        /// </summary>
        public float AddNearMiss(float missDistanceMeters, float bulletMassKg, float bulletSpeedMs, bool inCover, float morale01)
        {
            if (missDistanceMeters > 6.5f) return 0f;
            float proximity = SimMath.Clamp01(1f - missDistanceMeters / 6.5f);
            // Energy / crack factor: 5.45/5.56 ~ 1.0, 7.62/PKM ~ 1.35, 12.7mm ~ 1.9, pistol ~ 0.65
            float kinetic = 0.5f * Math.Max(0.002f, bulletMassKg) * bulletSpeedMs * bulletSpeedMs;
            float caliberFactor = SimMath.Clamp(SimMath.Pow(kinetic / 1400f, 0.35f), 0.55f, 2.2f);
            // Supersonic crack sharply increases fear
            float crackBonus = bulletSpeedMs > 340f ? 1.25f : 0.72f;
            // Rapid sustained fire compounds suppression
            BurstAccumulator = SimMath.Clamp(BurstAccumulator + 0.16f, 0f, 1f);
            float sustainedBonus = 1f + BurstAccumulator * 0.45f;
            // Cover dampens suppression slightly, low morale amplifies it
            float coverMult = inCover ? 0.62f : 1.0f;
            float moraleMult = SimMath.Lerp(1.45f, 0.85f, SimMath.Clamp01(morale01));

            float gain = (0.08f + 0.38f * proximity * proximity) * caliberFactor * crackBonus * sustainedBonus * coverMult * moraleMult;
            Level = SimMath.Clamp01(Level + gain);
            TimeSinceLastIncoming = 0f;

            if (missDistanceMeters < 1.8f && gain > 0.16f)
            {
                FlinchTimer = Math.Max(FlinchTimer, SimMath.Lerp(0.25f, 0.75f, proximity));
            }
            return gain;
        }

        /// <summary>
        /// Called when an explosion (grenade, RPG, VOG, drone) detonates nearby.
        /// </summary>
        public float AddExplosion(float distanceMeters, float blastPower, bool inCover)
        {
            float maxRadius = 26f * SimMath.Clamp(blastPower, 0.5f, 2.5f);
            if (distanceMeters > maxRadius) return 0f;
            float prox = SimMath.Clamp01(1f - distanceMeters / maxRadius);
            float gain = (0.25f + 0.75f * prox) * (inCover ? 0.72f : 1.0f);
            Level = SimMath.Clamp01(Level + gain);
            TimeSinceLastIncoming = 0f;
            FlinchTimer = Math.Max(FlinchTimer, 0.6f + 0.9f * prox);
            return gain;
        }

        /// <summary>
        /// Called when the soldier himself is hit or a squadmate falls nearby.
        /// </summary>
        public void AddCombatShock(float amount)
        {
            if (amount <= 0f) return;
            Level = SimMath.Clamp01(Level + amount);
            TimeSinceLastIncoming = 0f;
            FlinchTimer = Math.Max(FlinchTimer, amount * 0.9f);
        }

        public SuppressionSnapshot Step(float dt, bool inCover, bool commanderNearby, float morale01)
        {
            if (dt > 0f)
            {
                TimeSinceLastIncoming += dt;
                FlinchTimer = Math.Max(0f, FlinchTimer - dt);
                BurstAccumulator = SimMath.MoveTowards(BurstAccumulator, 0f, dt * 0.45f);

                // Suppression stays sticky for 1.6s right after incoming fire, then decays faster in cover / near commander
                if (TimeSinceLastIncoming > 1.2f)
                {
                    float baseDecay = inCover ? 0.24f : 0.14f;
                    if (commanderNearby) baseDecay *= 1.35f;
                    baseDecay *= SimMath.Lerp(0.65f, 1.25f, SimMath.Clamp01(morale01));
                    Level = SimMath.MoveTowards(Level, 0f, baseDecay * dt);
                }

                if (Level >= 0.70f)
                {
                    PinnedSeconds += dt;
                }
                else
                {
                    PinnedSeconds = Math.Max(0f, PinnedSeconds - dt * 0.5f);
                }
            }

            SuppressionPosture posture = SuppressionPosture.Normal;
            if (Level >= 0.72f || (Level >= 0.58f && !inCover && FlinchTimer > 0.1f))
            {
                posture = SuppressionPosture.PinnedProne;
            }
            else if (Level >= 0.35f || FlinchTimer > 0.05f)
            {
                posture = SuppressionPosture.Crouch;
            }

            return new SuppressionSnapshot
            {
                Level = Level,
                FlinchTimer = FlinchTimer,
                PinnedSeconds = PinnedSeconds,
                Posture = posture,
                AccuracyPenaltyDeg = Level * 3.8f + (FlinchTimer > 0f ? 2.5f : 0f),
                PeekDelayMultiplier = 1f + Level * 2.6f,
                SpeedMultiplier = posture == SuppressionPosture.PinnedProne ? 0.42f : (Level > 0.45f ? 0.85f : 1.0f),
                WantsImmediateCover = Level >= 0.42f && !inCover
            };
        }
    }
}
