using System;

namespace DummyWarMod.Simulation
{
    public enum MoraleState
    {
        Steady = 0,       // 62..100: full combat effectiveness
        Shaken = 1,       // 34..62 : cautious, seeks cover, worse accuracy
        Breaking = 2,     // 16..34 : refuses assault, falls back to safer positions
        Panicked = 3      //  0..16 : routing/fleeing away from threat, combat ineffective, surrender risk
    }

    public struct MoraleContext
    {
        public float Suppression;          // 0..1
        public float InjurySeverity;       // 0..1
        public int NearbyAliveAllies;      // Within ~28m
        public int NearbyVisibleEnemies;   // Within ~40m
        public bool InCover;
        public bool CommanderAliveNearby;  // Within ~35m
        public bool IsFlanked;             // Threat from side/rear
        public bool OutOfAmmo;
        public float SquadAverageMorale;   // 0..100 (cohesion pull)
    }

    public struct MoraleSnapshot
    {
        public float Morale;               // 0..100
        public float Morale01;             // 0..1
        public MoraleState State;
        public bool ShouldRetreat;
        public bool CombatIneffective;
        public float AccuracyMult;         // 1.0 = steady, >1 = worse spread
        public float AdvanceWillingness;   // 0..1
    }

    /// <summary>
    /// Pure simulation model for soldier & squad morale:
    /// Tracks cohesion, panic, tactical withdrawal, and loss of combat effectiveness.
    /// </summary>
    public sealed class MoraleModel
    {
        private float bravery = 0.65f;

        public float Morale { get; private set; } = 85f;
        public float Bravery
        {
            get => bravery;
            set => bravery = float.IsNaN(value) ? 0.65f : SimMath.Clamp(value, 0.2f, 0.98f);
        }
        public float PanicCooldown { get; private set; }
        public float LastShockAge { get; private set; } = 99f;

        public MoraleModel(float initialMorale = 85f, float bravery = 0.65f)
        {
            Morale = float.IsNaN(initialMorale) ? 85f : SimMath.Clamp(initialMorale, 0f, 100f);
            Bravery = bravery;
        }

        public void Reset(float initialMorale = 85f)
        {
            Morale = float.IsNaN(initialMorale) ? 85f : SimMath.Clamp(initialMorale, 0f, 100f);
            PanicCooldown = 0f;
            LastShockAge = 99f;
        }

        public void OnWounded(float severityDelta)
        {
            if (float.IsNaN(severityDelta) || severityDelta <= 0f) return;
            float loss = SimMath.Clamp(severityDelta * 42f, 4f, 38f) * SimMath.Lerp(1.25f, 0.7f, Bravery);
            ApplyShock(loss);
        }

        public void OnAllyKilledNearby(float distanceMeters, bool wasCommander)
        {
            if (float.IsNaN(distanceMeters)) return;
            float safeDist = Math.Max(0f, distanceMeters);
            if (safeDist > 35f && !wasCommander) return;
            float prox = wasCommander ? 1.0f : SimMath.Clamp01(1f - safeDist / 35f);
            float baseLoss = wasCommander ? 22f : (6f + 12f * prox);
            ApplyShock(baseLoss * SimMath.Lerp(1.3f, 0.65f, Bravery));
        }

        public void OnExplosionShock(float intensity01)
        {
            if (float.IsNaN(intensity01) || intensity01 <= 0f) return;
            ApplyShock(SimMath.Clamp01(intensity01) * 18f * SimMath.Lerp(1.25f, 0.75f, Bravery));
        }

        public void OnAllyRoutedNearby()
        {
            ApplyShock(6.5f * SimMath.Lerp(1.35f, 0.6f, Bravery));
        }

        public void OnObjectiveCaptured()
        {
            Morale = SimMath.Clamp(Morale + 14f, 0f, 100f);
            // Rally / objective capture breaks lingering panic lock when morale recovers past threshold
            if (Morale >= 26f)
                PanicCooldown = 0f;
            else
                PanicCooldown = Math.Max(0f, PanicCooldown - 3.5f);
        }

        public void OnSurrenderDemand(float pressure)
        {
            if (float.IsNaN(pressure) || pressure <= 0f) return;
            ApplyShock(SimMath.Clamp(pressure * 16f, 4f, 28f));
        }

        private void ApplyShock(float amount)
        {
            if (float.IsNaN(amount) || amount <= 0f) return;
            Morale = SimMath.Clamp(Morale - amount, 0f, 100f);
            LastShockAge = 0f;
        }

        public MoraleSnapshot Step(float dt, in MoraleContext ctx)
        {
            if (!float.IsNaN(dt) && dt > 0f)
            {
                LastShockAge += dt;
                PanicCooldown = Math.Max(0f, PanicCooldown - dt);

                float sup = float.IsNaN(ctx.Suppression) ? 0f : SimMath.Clamp01(ctx.Suppression);
                float inj = float.IsNaN(ctx.InjurySeverity) ? 0f : SimMath.Clamp01(ctx.InjurySeverity);
                float deltaPerSec = 0f;

                // Negative pressures
                if (sup > 0.35f)
                {
                    deltaPerSec -= (sup - 0.35f) * 14f;
                }
                if (inj > 0.25f)
                {
                    // Wounded soldier safely in cover with no incoming fire or visible threat doesn't spiral to 0 panic
                    float safeCoverScale = (ctx.InCover && sup < 0.25f && ctx.NearbyVisibleEnemies == 0) ? 0.35f : 1.0f;
                    deltaPerSec -= inj * 7.5f * safeCoverScale;
                }
                if (ctx.IsFlanked)
                {
                    deltaPerSec -= 5.5f;
                }
                if (ctx.OutOfAmmo)
                {
                    deltaPerSec -= 5.0f;
                }
                if (ctx.NearbyVisibleEnemies > ctx.NearbyAliveAllies + 1)
                {
                    int deficit = ctx.NearbyVisibleEnemies - (ctx.NearbyAliveAllies + 1);
                    deltaPerSec -= Math.Min(12f, deficit * 2.8f);
                }
                if (ctx.NearbyAliveAllies == 0 && ctx.NearbyVisibleEnemies > 0)
                {
                    deltaPerSec -= 4.5f; // Isolation dread
                }

                // Scale negative pressure by courage
                if (deltaPerSec < 0f)
                {
                    deltaPerSec *= SimMath.Lerp(1.30f, 0.65f, Bravery);
                }

                // Positive rally / recovery pressures
                if (sup < 0.25f && LastShockAge > 3.5f)
                {
                    float rally = ctx.InCover ? 4.2f : 2.0f;
                    if (ctx.CommanderAliveNearby) rally += 3.2f;
                    rally += Math.Min(3.5f, ctx.NearbyAliveAllies * 0.7f);
                    // Hurt soldiers rally slower
                    rally *= SimMath.Clamp01(1f - inj * 0.75f);
                    deltaPerSec += rally;
                }
                else if (ctx.CommanderAliveNearby)
                {
                    deltaPerSec += 1.6f; // Steadying presence under fire
                }

                // Squad cohesion pull: positive morale rally requires allies/commander nearby (no telepathic boost when isolated!),
                // while contagious rout (diff < 0) still depresses isolated survivors.
                if (!float.IsNaN(ctx.SquadAverageMorale) && ctx.SquadAverageMorale >= 0f)
                {
                    float diff = ctx.SquadAverageMorale - Morale;
                    if (diff < 0f || ctx.NearbyAliveAllies > 0 || ctx.CommanderAliveNearby)
                    {
                        deltaPerSec += SimMath.Clamp(diff * 0.08f, -4f, 4f);
                    }
                }

                Morale = SimMath.Clamp(Morale + deltaPerSec * dt, 0f, 100f);

                if (Morale < 16f)
                {
                    PanicCooldown = Math.Max(PanicCooldown, 5.5f);
                }
            }

            MoraleState state;
            if (Morale < 16f || (PanicCooldown > 0f && Morale < 26f))
                state = MoraleState.Panicked;
            else if (Morale < 34f)
                state = MoraleState.Breaking;
            else if (Morale < 62f)
                state = MoraleState.Shaken;
            else
                state = MoraleState.Steady;

            return new MoraleSnapshot
            {
                Morale = Morale,
                Morale01 = Morale * 0.01f,
                State = state,
                ShouldRetreat = state == MoraleState.Panicked || state == MoraleState.Breaking,
                CombatIneffective = state == MoraleState.Panicked,
                AccuracyMult = state == MoraleState.Steady ? 1.0f : (state == MoraleState.Shaken ? 1.28f : (state == MoraleState.Breaking ? 1.65f : 2.3f)),
                AdvanceWillingness = state == MoraleState.Steady ? 1.0f : (state == MoraleState.Shaken ? 0.55f : 0f)
            };
        }
    }
}
