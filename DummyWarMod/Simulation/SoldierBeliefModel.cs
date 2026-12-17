using System;

namespace DummyWarMod.Simulation
{
    public enum AlertLevel : byte
    {
        Unaware = 0,     // Calm patrol / idle; slower reaction to sudden ambush
        Suspicious = 1,  // Heard footsteps / faint cue; turns to check sector
        Alerted = 2,     // Confirmed threat cue (gunshot, blast, squad callout, or lost visual contact); searches last-known position
        Combat = 3       // Direct visual contact or active firefight
    }

    public enum BeliefSourceKind : byte
    {
        None = 0,
        Footstep = 1,
        Gunshot = 2,
        Explosion = 3,
        SquadCallout = 4,
        DirectSight = 5
    }

    /// <summary>
    /// Per-soldier subjective world-model state (never wallhack GPS):
    /// tracks alert tier, suspicion gauge, last-known/estimated enemy position, confidence decay,
    /// positional uncertainty expansion, sector search timeout, and false-alarm cooldown.
    /// </summary>
    public struct BeliefState
    {
        public AlertLevel Alert;
        public float Suspicion01;
        public bool HasThreatBelief;
        public SimVec3 BelievedEnemyPos;
        public float BeliefConfidence01;
        public float PositionUncertaintyM;
        public BeliefSourceKind LastSource;
        public float LastEvidenceAtSec;
        public float LastDirectSightAtSec;
        public float SearchElapsedSec;
        public float FalseAlarmCooldownUntilSec;
        public int PerceivedEnemyCount;
    }

    public struct BeliefSnapshot
    {
        public AlertLevel Alert;
        public float Suspicion01;
        public bool HasThreatBelief;
        public bool ShouldSearchLastKnown;
        public SimVec3 BelievedEnemyPos;
        public float BeliefConfidence01;
        public float PositionUncertaintyM;
        public float ReactionDelayMultiplier; // 1.35x when Unaware .. 0.78x when Alerted/Combat
        public float CautiousPostureBonus01;  // Extra crouch/cover alertness when Suspicious/Alerted
        public BeliefSourceKind LastSource;
    }

    /// <summary>
    /// Pure zero-GC simulation model for each soldier's subjective "world picture" (AlertLevel + BeliefState).
    /// Bridges visual sightings, footsteps, gunfire, explosions, and squad callouts into believable alertness,
    /// reaction speed, last-known-position search, and natural de-escalation when the sector checks clear.
    /// </summary>
    public sealed class SoldierBeliefModel
    {
        private BeliefState state;

        public BeliefState State => state;
        public AlertLevel Alert => state.Alert;

        public SoldierBeliefModel()
        {
            Reset();
        }

        public void Reset()
        {
            state = new BeliefState
            {
                Alert = AlertLevel.Unaware,
                Suspicion01 = 0f,
                HasThreatBelief = false,
                BelievedEnemyPos = default,
                BeliefConfidence01 = 0f,
                PositionUncertaintyM = 12f,
                LastSource = BeliefSourceKind.None,
                LastEvidenceAtSec = -100f,
                LastDirectSightAtSec = -100f,
                SearchElapsedSec = 0f,
                FalseAlarmCooldownUntilSec = -100f,
                PerceivedEnemyCount = 0
            };
        }

        public void ObserveDirectSight(SimVec3 enemyPos, int enemyCount, float nowSec)
        {
            nowSec = SimMath.Sanitize(nowSec);
            state.Alert = AlertLevel.Combat;
            state.Suspicion01 = 1.0f;
            state.HasThreatBelief = true;
            state.BelievedEnemyPos = enemyPos;
            state.BeliefConfidence01 = 1.0f;
            state.PositionUncertaintyM = 0.8f;
            state.LastSource = BeliefSourceKind.DirectSight;
            state.LastEvidenceAtSec = nowSec;
            state.LastDirectSightAtSec = nowSec;
            state.SearchElapsedSec = 0f;
            state.PerceivedEnemyCount = Math.Max(1, enemyCount);
        }

        public void ObserveAcousticCue(
            BeliefSourceKind source,
            SimVec3 approxOrigin,
            float loudness01,
            float distanceM,
            float nowSec,
            int deterministicSeed)
        {
            nowSec = SimMath.Sanitize(nowSec);
            float loud = SimMath.Clamp01(SimMath.Sanitize(loudness01));
            float dist = SimMath.Max(0f, SimMath.Sanitize(distanceM));

            // Suppress weak false-alarm cues right after visually confirming a sector clear
            if (source == BeliefSourceKind.Footstep && loud < 0.45f && nowSec < state.FalseAlarmCooldownUntilSec)
                return;

            // Never downgrade or overwrite fresh direct visual contact (< 2.5s old) with fuzzy acoustic guess
            bool freshSight = state.LastSource == BeliefSourceKind.DirectSight && (nowSec - state.LastDirectSightAtSec) < 2.5f;

            float baseErr = source == BeliefSourceKind.Footstep ? (1.8f + dist * 0.14f)
                : (source == BeliefSourceKind.Explosion ? (2.2f + dist * 0.10f) : (3.0f + dist * 0.12f));
            float uncertainty = SimMath.Clamp(baseErr, 1.8f, 14.0f);

            // Deterministic fuzzy angular/range offset (never exact GPS wallhack!)
            uint h = unchecked((uint)deterministicSeed * 747796405u + (uint)source * 2891336453u);
            float ang = ((h & 0xFFFFu) / 65535f) * 6.2831853f;
            float mag = (((h >> 16) & 0xFFFFu) / 65535f * 0.60f + 0.25f) * uncertainty;
            SimVec3 fuzzyPos = new SimVec3(
                approxOrigin.X + (float)Math.Cos(ang) * mag,
                approxOrigin.Y,
                approxOrigin.Z + (float)Math.Sin(ang) * mag);

            float suspGain = source == BeliefSourceKind.Explosion ? (0.48f + loud * 0.35f)
                : (source == BeliefSourceKind.Gunshot ? (0.42f + loud * 0.38f)
                : (0.24f + loud * 0.44f));
            state.Suspicion01 = SimMath.Clamp01(Math.Max(state.Suspicion01, suspGain) + suspGain * 0.25f);

            if (!freshSight)
            {
                state.HasThreatBelief = true;
                state.BelievedEnemyPos = fuzzyPos;
                state.PositionUncertaintyM = uncertainty;
                state.BeliefConfidence01 = SimMath.Clamp(source == BeliefSourceKind.Footstep ? (0.48f + loud * 0.30f) : (0.65f + loud * 0.25f), 0.35f, 0.92f);
                state.LastSource = source;
                state.LastEvidenceAtSec = nowSec;
                state.SearchElapsedSec = 0f;
                state.PerceivedEnemyCount = Math.Max(1, state.PerceivedEnemyCount);
            }

            if (state.Alert < AlertLevel.Combat)
            {
                if (source == BeliefSourceKind.Gunshot || source == BeliefSourceKind.Explosion || state.Suspicion01 >= 0.65f)
                    state.Alert = AlertLevel.Alerted;
                else if (state.Suspicion01 >= 0.28f)
                    state.Alert = AlertLevel.Suspicious;
            }
        }

        public void ObserveSquadIntel(SimVec3 estimatedPos, float uncertaintyM, int enemyCount, float nowSec)
        {
            nowSec = SimMath.Sanitize(nowSec);
            bool freshSight = state.LastSource == BeliefSourceKind.DirectSight && (nowSec - state.LastDirectSightAtSec) < 2.5f;
            state.Suspicion01 = Math.Max(state.Suspicion01, 0.72f);
            if (state.Alert < AlertLevel.Alerted) state.Alert = AlertLevel.Alerted;

            if (!freshSight)
            {
                state.HasThreatBelief = true;
                state.BelievedEnemyPos = estimatedPos;
                state.PositionUncertaintyM = SimMath.Clamp(SimMath.Sanitize(uncertaintyM), 2.5f, 14.0f);
                state.BeliefConfidence01 = Math.Max(state.BeliefConfidence01, 0.76f);
                state.LastSource = BeliefSourceKind.SquadCallout;
                state.LastEvidenceAtSec = nowSec;
                state.SearchElapsedSec = 0f;
                state.PerceivedEnemyCount = Math.Max(1, enemyCount);
            }
        }

        public BeliefSnapshot Step(
            float dt,
            float nowSec,
            SimVec3 selfPos,
            bool hasDirectSightNow,
            bool underFireNow,
            bool visuallyClearedBelievedSector,
            float discipline01)
        {
            dt = SimMath.SafeDt(dt);
            nowSec = SimMath.Sanitize(nowSec);
            float disc = SimMath.Clamp01(SimMath.Sanitize(discipline01));

            if (hasDirectSightNow)
            {
                state.Alert = AlertLevel.Combat;
                state.Suspicion01 = 1.0f;
                state.BeliefConfidence01 = 1.0f;
                state.LastDirectSightAtSec = nowSec;
                state.LastEvidenceAtSec = nowSec;
                state.SearchElapsedSec = 0f;
            }
            else if (underFireNow)
            {
                if (state.Alert < AlertLevel.Combat) state.Alert = AlertLevel.Combat;
                state.Suspicion01 = Math.Max(state.Suspicion01, 0.90f);
                state.LastEvidenceAtSec = nowSec;
            }
            else if (dt > 0f)
            {
                float secSinceEvidence = Math.Max(0f, nowSec - state.LastEvidenceAtSec);
                float searchLimitSec = SimMath.Lerp(8.5f, 16.5f, disc);

                if (state.HasThreatBelief)
                {
                    state.SearchElapsedSec += dt;
                    // Visually clearing the believed sector collapses stale belief rapidly!
                    float confDecay = visuallyClearedBelievedSector ? 0.42f : (0.045f + (1f - disc) * 0.025f);
                    state.BeliefConfidence01 = Math.Max(0f, state.BeliefConfidence01 - confDecay * dt);
                    state.PositionUncertaintyM = Math.Min(18.0f, state.PositionUncertaintyM + dt * 0.35f);

                    if (visuallyClearedBelievedSector && state.BeliefConfidence01 <= 0.18f)
                    {
                        state.HasThreatBelief = false;
                        state.BeliefConfidence01 = 0f;
                        state.Suspicion01 = Math.Min(state.Suspicion01, 0.38f);
                        state.FalseAlarmCooldownUntilSec = nowSec + 4.5f;
                    }
                    else if (state.SearchElapsedSec >= searchLimitSec || state.BeliefConfidence01 <= 0.05f)
                    {
                        state.HasThreatBelief = false;
                        state.BeliefConfidence01 = 0f;
                    }
                }

                // Step down AlertLevel smoothly when no fresh combat evidence arrives
                if (state.Alert == AlertLevel.Combat && (nowSec - state.LastDirectSightAtSec) >= 3.2f && secSinceEvidence >= 2.5f)
                {
                    state.Alert = AlertLevel.Alerted;
                }

                float suspDecay = state.HasThreatBelief ? 0.018f : (0.055f + (1f - disc) * 0.020f);
                if (visuallyClearedBelievedSector) suspDecay *= 2.4f;
                state.Suspicion01 = Math.Max(0f, state.Suspicion01 - suspDecay * dt);

                if (state.Alert == AlertLevel.Alerted && !state.HasThreatBelief && state.Suspicion01 < 0.50f)
                {
                    state.Alert = AlertLevel.Suspicious;
                }
                if (state.Alert == AlertLevel.Suspicious && state.Suspicion01 < 0.16f)
                {
                    state.Alert = AlertLevel.Unaware;
                    state.PerceivedEnemyCount = 0;
                }
            }

            float reactMult = state.Alert == AlertLevel.Combat ? 0.78f
                : (state.Alert == AlertLevel.Alerted ? 0.86f
                : (state.Alert == AlertLevel.Suspicious ? 1.04f : 1.35f));

            float postureBonus = state.Alert == AlertLevel.Alerted ? 0.35f
                : (state.Alert == AlertLevel.Suspicious ? 0.20f : 0f);

            bool shouldSearch = !hasDirectSightNow
                && state.HasThreatBelief
                && state.BeliefConfidence01 >= 0.25f
                && (state.Alert == AlertLevel.Alerted || state.Alert == AlertLevel.Suspicious);

            return new BeliefSnapshot
            {
                Alert = state.Alert,
                Suspicion01 = state.Suspicion01,
                HasThreatBelief = state.HasThreatBelief,
                ShouldSearchLastKnown = shouldSearch,
                BelievedEnemyPos = state.BelievedEnemyPos,
                BeliefConfidence01 = state.BeliefConfidence01,
                PositionUncertaintyM = state.PositionUncertaintyM,
                ReactionDelayMultiplier = reactMult,
                CautiousPostureBonus01 = postureBonus,
                LastSource = state.LastSource
            };
        }
    }
}
