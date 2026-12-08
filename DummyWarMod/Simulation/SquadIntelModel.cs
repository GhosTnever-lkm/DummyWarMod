using System;

namespace DummyWarMod.Simulation
{
    public struct SquadContactReport
    {
        public bool Active;
        public int ReporterId;
        public SimVec3 EstimatedPos;
        public float UncertaintyRadiusM;
        public int EstimatedEnemyCount; // 1 = single enemy, >=2 = group!
        public float ReportedAtSec;
        public float ExpiresAtSec;
        public float Confidence01;
        public float LookedAtSectorSec;
    }

    public struct SpotCalloutInput
    {
        public int SpotterId;
        public SimVec3 SpotterPos;
        public SimVec3 EnemyActualPos;
        public int NearbyEnemiesAtTarget;
        public float NowSec;
        public bool SpotterAlive;
        public bool SpotterConscious;
        public bool EnemyCurrentlyVisible;
        public bool ThroatDamaged;
        public bool MouthJawDamaged;
        public bool LungDamaged;
        public bool WindKnockedOut;
        public float SpotterStress01;
    }

    /// <summary>
    /// Pure simulation model for realistic human squad combat communication ("я видел в той стороне противника / группу!")
    /// with fuzzy positional error, rapid 8-13s memory decay, combat distraction preemption, and sector-clear forgetting
    /// so bots NEVER telepathically lock onto enemies or fixate forever on stale markers!
    /// Also provides steering & facing hysteresis to prevent active-ragdoll left-right oscillation.
    /// </summary>
    public sealed class SquadIntelModel
    {
        public SquadContactReport CurrentReport;
        private float nextSpotBroadcastAllowedAt;
        private SimVec3 lastBroadcastTargetPos;

        // Anti-oscillation hysteresis state per bot
        private int lockedAvoidSide;          // -1 or +1
        private float avoidSideLockedUntil;
        private int lockedTargetId;
        private float targetLockedUntil;
        private SimVec3 smoothedFaceDir = new SimVec3(0f, 0f, 1f);

        public void Reset()
        {
            CurrentReport = default;
            nextSpotBroadcastAllowedAt = 0f;
            lastBroadcastTargetPos = SimVec3.Zero;
            lockedAvoidSide = 0;
            avoidSideLockedUntil = 0f;
            lockedTargetId = 0;
            targetLockedUntil = 0f;
            smoothedFaceDir = new SimVec3(0f, 0f, 1f);
        }

        /// <summary>
        /// Checks whether this spotter can vocally call out a newly spotted enemy/group to nearby squadmates.
        /// </summary>
        public bool TryEmitSpotCallout(in SpotCalloutInput inp, out float maxVocalRangeM)
        {
            maxVocalRangeM = 0f;
            if (!inp.SpotterAlive || !inp.SpotterConscious || !inp.EnemyCurrentlyVisible)
                return false;

            // Wounded in mouth, jaw, throat, or wind knocked out -> CANNOT shout enemy callout!
            if (inp.ThroatDamaged || inp.MouthJawDamaged || inp.WindKnockedOut)
                return false;

            if (inp.NowSec < nextSpotBroadcastAllowedAt)
            {
                // Allow early update ONLY if enemy moved > 18m from last reported spot and >= 3.5s passed
                bool movedFar = (inp.EnemyActualPos - lastBroadcastTargetPos).SqrMagnitude > 18f * 18f;
                if (!movedFar || inp.NowSec < nextSpotBroadcastAllowedAt - 5.0f)
                    return false;
            }

            // Punctured lung severely limits vocal range (short breathless warning to immediate buddy within 11m only)
            maxVocalRangeM = inp.LungDamaged ? 11.0f : 38.0f;
            nextSpotBroadcastAllowedAt = inp.NowSec + 8.5f;
            lastBroadcastTargetPos = inp.EnemyActualPos;
            return true;
        }

        /// <summary>
        /// Receives a squadmate's directional contact callout as an approximate sector (NEVER exact GPS lock!).
        /// </summary>
        public void ReceiveSquadCallout(
            int reporterId,
            SimVec3 receiverPos,
            SimVec3 enemyActualPos,
            int enemyCount,
            float receiverStress01,
            float receiverComposure01,
            float nowSec,
            int deterministicSeed)
        {
            float dist = (enemyActualPos - receiverPos).Magnitude;
            // Realistic human bearing/range estimation error: 3.5m .. 11.5m
            float errRadius = SimMath.Clamp(3.2f + dist * 0.085f + receiverStress01 * 4.8f - receiverComposure01 * 1.6f, 2.8f, 12.0f);

            // Deterministic pseudo-random offset on XZ plane
            uint h = (uint)(deterministicSeed * 747796405 + reporterId * 2891336453u);
            float ang = ((h & 0xFFFFu) / 65535f) * 6.2831853f;
            float mag = (((h >> 16) & 0xFFFFu) / 65535f * 0.65f + 0.35f) * errRadius;
            SimVec3 fuzzyPos = new SimVec3(
                enemyActualPos.X + (float)Math.Cos(ang) * mag,
                enemyActualPos.Y,
                enemyActualPos.Z + (float)Math.Sin(ang) * mag);

            // Fast combat memory window (7.5s under heavy stress .. 12.5s when calm; never infinite!)
            float memorySec = SimMath.Clamp(11.5f - receiverStress01 * 4.0f + receiverComposure01 * 1.5f, 6.5f, 13.0f);

            CurrentReport = new SquadContactReport
            {
                Active = true,
                ReporterId = reporterId,
                EstimatedPos = fuzzyPos,
                UncertaintyRadiusM = errRadius,
                EstimatedEnemyCount = SimMath.Max(1, enemyCount),
                ReportedAtSec = nowSec,
                ExpiresAtSec = nowSec + memorySec,
                Confidence01 = 1.0f,
                LookedAtSectorSec = 0f
            };
        }

        /// <summary>
        /// Updates contact memory decay and immediately forgets stale reports when distracted by combat or once checked!
        /// </summary>
        public SquadContactReport StepMemory(
            float dt,
            float nowSec,
            SimVec3 myPos,
            bool hasDirectVisualEnemy,
            bool tookHitOrHeavySuppression,
            bool heardCloserThreat,
            bool hasClearLineOfSightToReportedSpot)
        {
            if (!CurrentReport.Active) return default;

            // 1. Time expiration
            if (nowSec >= CurrentReport.ExpiresAtSec)
            {
                CurrentReport = default;
                return default;
            }

            // 2. Combat distraction interrupts: direct visual threat, getting shot/pinned, or closer gunfire!
            if (hasDirectVisualEnemy || tookHitOrHeavySuppression || heardCloserThreat)
            {
                CurrentReport = default;
                return default;
            }

            // 3. Sector checked & empty: if looking directly at the reported area or standing right near it and nobody is there -> forget fast!
            float distSq = (CurrentReport.EstimatedPos - myPos).SqrMagnitude;
            if (hasClearLineOfSightToReportedSpot || distSq < 9.5f * 9.5f)
            {
                CurrentReport.LookedAtSectorSec += SimMath.Max(0f, dt);
                if (CurrentReport.LookedAtSectorSec >= 2.2f)
                {
                    CurrentReport = default;
                    return default;
                }
            }

            float totalDur = SimMath.Max(0.5f, CurrentReport.ExpiresAtSec - CurrentReport.ReportedAtSec);
            CurrentReport.Confidence01 = SimMath.Clamp01((CurrentReport.ExpiresAtSec - nowSec) / totalDur);
            return CurrentReport;
        }

        /// <summary>
        /// Eliminates left-right obstacle-avoidance tangent flipping when moving nearly perpendicular to a wall/cover!
        /// </summary>
        public int StabilizeAvoidTangentSign(float dotTangWithGoalDir, float nowSec, int fallbackInstanceId)
        {
            // Strong directional alignment (> 0.22): follow natural tangent and refresh lock
            if (Math.Abs(dotTangWithGoalDir) > 0.22f)
            {
                lockedAvoidSide = dotTangWithGoalDir >= 0f ? 1 : -1;
                avoidSideLockedUntil = nowSec + 1.35f;
                return lockedAvoidSide;
            }

            // Inside deadband [-0.22, +0.22]: keep locked side so puppet NEVER waddles left-right-left-right!
            if (lockedAvoidSide != 0 && nowSec < avoidSideLockedUntil)
            {
                return lockedAvoidSide;
            }

            lockedAvoidSide = ((fallbackInstanceId & 1) == 0) ? 1 : -1;
            avoidSideLockedUntil = nowSec + 1.35f;
            return lockedAvoidSide;
        }

        /// <summary>
        /// Target switching hysteresis: prevents rapid 10Hz target flickering between two equidistant enemies.
        /// </summary>
        public bool ShouldAcceptNewTarget(int candidateId, float candidateDist, float currentTargetDist, bool currentTargetVisible, float nowSec)
        {
            if (lockedTargetId == 0 || candidateId == lockedTargetId)
            {
                lockedTargetId = candidateId;
                targetLockedUntil = nowSec + 1.25f;
                return true;
            }

            // Always switch if current target lost visibility and new one is much closer, or new threat is point-blank!
            if (candidateDist < 8.0f && candidateDist < currentTargetDist * 0.65f)
            {
                lockedTargetId = candidateId;
                targetLockedUntil = nowSec + 1.25f;
                return true;
            }

            if (nowSec < targetLockedUntil && currentTargetVisible && candidateDist > currentTargetDist * 0.72f)
            {
                return false;
            }

            lockedTargetId = candidateId;
            targetLockedUntil = nowSec + 1.25f;
            return true;
        }

        /// <summary>
        /// Angular deadband filter for look/facing vector to stop micro-oscillation of active-ragdoll trunk.
        /// </summary>
        public SimVec3 FilterFacingDirection(SimVec3 desiredDir, float dt)
        {
            SimVec3 flat = new SimVec3(desiredDir.X, 0f, desiredDir.Z);
            if (flat.SqrMagnitude < 1e-4f) return smoothedFaceDir;
            flat = flat.Normalized();

            float dot = SimVec3.Dot(smoothedFaceDir, flat);
            // Ignore tiny < 5.5 degree jitter
            if (dot > 0.995f) return smoothedFaceDir;

            float alpha = SimMath.Clamp01(dt * 8.5f);
            SimVec3 blended = (smoothedFaceDir * (1f - alpha) + flat * alpha);
            if (blended.SqrMagnitude > 1e-5f)
                smoothedFaceDir = blended.Normalized();
            return smoothedFaceDir;
        }
    }
}
