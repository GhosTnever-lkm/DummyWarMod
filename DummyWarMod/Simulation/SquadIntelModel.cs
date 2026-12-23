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
        private bool hasSmoothedFaceDir;

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        private static bool IsFinite(SimVec3 v) => IsFinite(v.X) && IsFinite(v.Y) && IsFinite(v.Z);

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
            hasSmoothedFaceDir = false;
        }

        /// <summary>
        /// Checks whether this spotter can vocally call out a newly spotted enemy/group to nearby squadmates.
        /// </summary>
        public bool TryEmitSpotCallout(in SpotCalloutInput inp, out float maxVocalRangeM)
        {
            maxVocalRangeM = 0f;
            if (!inp.SpotterAlive || !inp.SpotterConscious || !inp.EnemyCurrentlyVisible || !IsFinite(inp.NowSec) || !IsFinite(inp.EnemyActualPos))
                return false;

            // Wounded in mouth, jaw, throat, or wind knocked out -> CANNOT shout enemy callout!
            if (inp.ThroatDamaged || inp.MouthJawDamaged || inp.WindKnockedOut)
                return false;

            if (!IsFinite(nextSpotBroadcastAllowedAt)) nextSpotBroadcastAllowedAt = 0f;
            if (inp.NowSec < nextSpotBroadcastAllowedAt)
            {
                // Allow early update ONLY if enemy moved > 18m from last reported spot and >= 3.5s passed
                float moveSq = (inp.EnemyActualPos - lastBroadcastTargetPos).SqrMagnitude;
                bool movedFar = IsFinite(moveSq) && moveSq > 18f * 18f;
                if (!movedFar || inp.NowSec < nextSpotBroadcastAllowedAt - 5.0f)
                    return false;
            }

            // Punctured lung severely limits vocal range (short breathless warning to immediate buddy within 11m only);
            // heavy suppression/stress mildly attenuates clear shout reach.
            float stress = !IsFinite(inp.SpotterStress01) ? 0f : SimMath.Clamp01(inp.SpotterStress01);
            float baseRange = inp.LungDamaged ? 11.0f : 38.0f;
            maxVocalRangeM = baseRange * SimMath.Lerp(1.0f, 0.74f, stress);
            float nextAllowed = inp.NowSec + 8.5f;
            nextSpotBroadcastAllowedAt = IsFinite(nextAllowed) ? nextAllowed : inp.NowSec;
            lastBroadcastTargetPos = inp.EnemyActualPos;
            return true;
        }

        /// <summary>
        /// Receives a squadmate's directional contact callout as an approximate sector (NEVER exact GPS lock!).
        /// Preserves a fresher, significantly closer active threat report from another reporter instead of overwriting it.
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
            if (!IsFinite(nowSec) || !IsFinite(receiverPos) || !IsFinite(enemyActualPos)) return;

            float dist = SimVec3.FlatDistance(enemyActualPos, receiverPos);
            if (!IsFinite(dist) || dist < 0f) return;
            if (CurrentReport.Active && nowSec < CurrentReport.ExpiresAtSec && reporterId != CurrentReport.ReporterId)
            {
                float existingDist = SimVec3.FlatDistance(CurrentReport.EstimatedPos, receiverPos);
                float existingAge = nowSec - CurrentReport.ReportedAtSec;
                if (IsFinite(existingDist) && IsFinite(existingAge) && existingAge >= 0f && existingAge < 3.5f && existingDist < dist * 0.65f && CurrentReport.Confidence01 >= 0.45f)
                {
                    return;
                }
            }

            float stress = !IsFinite(receiverStress01) ? 0f : SimMath.Clamp01(receiverStress01);
            float composure = !IsFinite(receiverComposure01) ? 0.5f : SimMath.Clamp01(receiverComposure01);

            // Realistic human bearing/range estimation error: 2.8m .. 12.0m
            float errRadius = SimMath.Clamp(3.2f + dist * 0.085f + stress * 4.8f - composure * 1.6f, 2.8f, 12.0f);

            // Deterministic pseudo-random offset on XZ plane
            uint h = unchecked((uint)deterministicSeed * 747796405u + (uint)reporterId * 2891336453u);
            float ang = ((h & 0xFFFFu) / 65535f) * 6.2831853f;
            float mag = (((h >> 16) & 0xFFFFu) / 65535f * 0.65f + 0.35f) * errRadius;
            SimVec3 fuzzyPos = new SimVec3(
                enemyActualPos.X + (float)Math.Cos(ang) * mag,
                enemyActualPos.Y,
                enemyActualPos.Z + (float)Math.Sin(ang) * mag);
            if (!IsFinite(fuzzyPos)) return;

            // Fast combat memory window (6.5s under heavy stress .. 13.0s when calm; never infinite!)
            float memorySec = SimMath.Clamp(11.5f - stress * 4.0f + composure * 1.5f, 6.5f, 13.0f);

            CurrentReport = new SquadContactReport
            {
                Active = true,
                ReporterId = reporterId,
                EstimatedPos = fuzzyPos,
                UncertaintyRadiusM = errRadius,
                EstimatedEnemyCount = SimMath.Max(1, enemyCount),
                ReportedAtSec = nowSec,
                ExpiresAtSec = IsFinite(nowSec + memorySec) ? nowSec + memorySec : nowSec,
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
            if (!IsFinite(nowSec)) return CurrentReport;
            if (!IsFinite(CurrentReport.ExpiresAtSec) || !IsFinite(CurrentReport.ReportedAtSec)) { CurrentReport = default; return default; }
            dt = (!IsFinite(dt) || dt < 0f) ? 0f : SimMath.SafeDt(dt);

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

            // 3. Sector checked & empty: only clear when actively looking with LOS OR standing right on top of the spot
            //    (tight 3.5m radius + same floor avoids forgetting CQB room callouts through solid walls!).
            float safeDt = (!IsFinite(dt) || dt < 0f) ? 0f : dt;
            if (!IsFinite(CurrentReport.LookedAtSectorSec)) CurrentReport.LookedAtSectorSec = 0f;
            float flatDistSq = (CurrentReport.EstimatedPos - myPos).FlatSqrMagnitude;
            float vertDelta = Math.Abs(CurrentReport.EstimatedPos.Y - myPos.Y);
            bool rightOnSpot = IsFinite(myPos) && IsFinite(CurrentReport.EstimatedPos) && IsFinite(flatDistSq) && IsFinite(vertDelta) && flatDistSq < 3.5f * 3.5f && vertDelta < 2.2f;
            if (hasClearLineOfSightToReportedSpot || rightOnSpot)
            {
                CurrentReport.LookedAtSectorSec += safeDt;
                if (CurrentReport.LookedAtSectorSec >= 2.2f)
                {
                    CurrentReport = default;
                    return default;
                }
            }
            else if (CurrentReport.LookedAtSectorSec > 0f)
            {
                CurrentReport.LookedAtSectorSec = Math.Max(0f, CurrentReport.LookedAtSectorSec - safeDt * 0.5f);
            }

            float totalDur = SimMath.Max(0.5f, CurrentReport.ExpiresAtSec - CurrentReport.ReportedAtSec);
            float conf = (CurrentReport.ExpiresAtSec - nowSec) / totalDur;
            CurrentReport.Confidence01 = IsFinite(conf) ? SimMath.Clamp01(conf) : 0f;
            return CurrentReport;
        }

        /// <summary>
        /// Eliminates left-right obstacle-avoidance tangent flipping when moving nearly perpendicular to a wall/cover!
        /// Uses Schmitt-trigger hysteresis and sliding lease renewal so long wall slides never flip mid-way.
        /// </summary>
        public int StabilizeAvoidTangentSign(float dotTangWithGoalDir, float nowSec, int fallbackInstanceId)
        {
            if (!IsFinite(dotTangWithGoalDir)) dotTangWithGoalDir = 0f;
            if (!IsFinite(nowSec)) nowSec = 0f;
            if (!IsFinite(avoidSideLockedUntil)) avoidSideLockedUntil = 0f;

            // Active lock: require strong opposing signal (< -0.35) to flip sides; renew lease while sliding along obstacle
            if (lockedAvoidSide != 0 && nowSec < avoidSideLockedUntil)
            {
                if (dotTangWithGoalDir * lockedAvoidSide < -0.35f)
                {
                    lockedAvoidSide = dotTangWithGoalDir >= 0f ? 1 : -1;
                    avoidSideLockedUntil = nowSec + 1.35f;
                    return lockedAvoidSide;
                }

                avoidSideLockedUntil = Math.Max(avoidSideLockedUntil, nowSec + 0.65f);
                return lockedAvoidSide;
            }

            // Fresh acquisition: follow clear goal lean (> 0.06), falling back to deterministic parity only when dead-on
            if (Math.Abs(dotTangWithGoalDir) > 0.06f)
                lockedAvoidSide = dotTangWithGoalDir >= 0f ? 1 : -1;
            else
                lockedAvoidSide = ((fallbackInstanceId & 1) == 0) ? 1 : -1;

            avoidSideLockedUntil = nowSec + 1.35f;
            return lockedAvoidSide;
        }

        /// <summary>
        /// Target switching hysteresis: prevents rapid 10Hz target flickering between two equidistant enemies
        /// without creating an infinite lock when re-checking the current target.
        /// </summary>
        public bool ShouldAcceptNewTarget(int candidateId, float candidateDist, float currentTargetDist, bool currentTargetVisible, float nowSec)
        {
            if (candidateId == 0 || !IsFinite(nowSec)) return false;
            if (!IsFinite(candidateDist) || candidateDist < 0f) candidateDist = 999f;
            if (!IsFinite(currentTargetDist) || currentTargetDist < 0f) currentTargetDist = 999f;
            if (!IsFinite(targetLockedUntil)) targetLockedUntil = 0f;

            // Re-evaluating the currently locked target is always valid, but must NOT push targetLockedUntil forever!
            if (candidateId == lockedTargetId)
            {
                return true;
            }

            if (lockedTargetId == 0)
            {
                lockedTargetId = candidateId;
                targetLockedUntil = nowSec + 1.25f;
                return true;
            }

            // Always switch immediately when a point-blank threat (< 8m) rushes much closer than current target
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
        /// Uses shortest-arc XZ angular rotation (eliminates 180-degree linear-lerp deadlock and cold-start snap).
        /// </summary>
        public SimVec3 FilterFacingDirection(SimVec3 desiredDir, float dt)
        {
            if (!IsFinite(desiredDir.X) || !IsFinite(desiredDir.Z)) return smoothedFaceDir;

            SimVec3 flat = new SimVec3(desiredDir.X, 0f, desiredDir.Z);
            float sqr = flat.SqrMagnitude;
            if (!IsFinite(sqr) || sqr < 1e-4f) return smoothedFaceDir;
            flat = flat.Normalized();

            if (!hasSmoothedFaceDir)
            {
                smoothedFaceDir = flat;
                hasSmoothedFaceDir = true;
                return smoothedFaceDir;
            }

            if (!IsFinite(dt) || dt <= 0f) return smoothedFaceDir;

            float rawDot = SimVec3.Dot(smoothedFaceDir, flat);
            if (!IsFinite(rawDot)) return smoothedFaceDir;
            float dot = SimMath.Clamp(rawDot, -1f, 1f);
            // Ignore tiny < 5.7 degree jitter
            if (dot > 0.995f) return smoothedFaceDir;

            float crossY = smoothedFaceDir.Z * flat.X - smoothedFaceDir.X * flat.Z;
            if (!IsFinite(crossY)) return smoothedFaceDir;
            double angle = Math.Atan2(crossY, dot);
            float scaled = dt * 8.5f;
            float alpha = IsFinite(scaled) ? SimMath.Clamp01(scaled) : 1f;
            double step = angle * alpha;
            float cos = (float)Math.Cos(step);
            float sin = (float)Math.Sin(step);
            SimVec3 rotated = new SimVec3(
                smoothedFaceDir.X * cos + smoothedFaceDir.Z * sin,
                0f,
                -smoothedFaceDir.X * sin + smoothedFaceDir.Z * cos);
            if (rotated.SqrMagnitude > 1e-5f)
                smoothedFaceDir = rotated.Normalized();
            return smoothedFaceDir;
        }
    }
}
