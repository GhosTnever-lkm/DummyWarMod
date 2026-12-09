using System;
using System.Collections.Generic;

namespace DummyWarMod.Simulation
{
    public enum FireteamRole
    {
        BaseOfFire = 0,  // Suppresses enemy from cover / overwatch
        FlankLeft = 1,   // Sweeps left around enemy facing
        FlankRight = 2,  // Sweeps right around enemy facing
        AssaultCap = 3,  // Pushes directly into capture zone / objective
        SupportMedic = 4 // Stays just behind line for CASEVAC & healing
    }

    public struct KillzoneEntry
    {
        public SimVec3 Position;
        public float Timestamp;
        public float DangerWeight;
    }

    public struct CoverCandidate
    {
        public int Index;
        public SimVec3 Position;
        public SimVec3 Facing;
        public float ArcDeg;
        public bool Low;
        public bool OccupiedByOther;
        public bool Crowded;
    }

    public struct CapturePointState
    {
        public int Index;
        public SimVec3 Position;
        public float Radius;
        public int Owner;          // -1 neutral, 0 alpha, 1 bravo
        public bool HomeBase;
        public int FriendlyPresent;
        public int EnemyPresent;
        public int NearbyEnemies;
        public float StuckSeconds;
    }

    /// <summary>
    /// Pure simulation tactical coordinator:
    /// - Fireteam roles & coordinated bounding overwatch (suppress + flank + assault)
    /// - Orthogonal flank waypoint computation avoiding killzones
    /// - Smart cover selection (elevation, protection arc, flanking angle, killzone avoidance)
    /// - Capture point prioritization & deadlock breaking
    /// </summary>
    public static class TacticalCoordinatorModel
    {
        public static FireteamRole AssignRole(int indexInSquad, int squadSize, bool isMedic, bool isGunnerOrSniper)
        {
            if (isMedic) return FireteamRole.SupportMedic;
            if (isGunnerOrSniper) return FireteamRole.BaseOfFire;
            if (squadSize <= 2) return FireteamRole.AssaultCap;

            int slot = ((indexInSquad % 5) + 5) % 5;
            switch (slot)
            {
                case 0: return FireteamRole.BaseOfFire;
                case 1: return FireteamRole.FlankLeft;
                case 2: return FireteamRole.AssaultCap;
                case 3: return FireteamRole.FlankRight;
                default: return FireteamRole.AssaultCap;
            }
        }

        /// <summary>
        /// Computes a flanking staging waypoint orthogonal to the line from unitPos to targetPos.
        /// Supports both outdoor engagements and close CQB swings (>= 6m), preserving slope/floor Y elevation.
        /// </summary>
        public static SimVec3 ComputeFlankWaypoint(SimVec3 unitPos, SimVec3 targetPos, FireteamRole role, float flankOffsetMeters = 24f)
        {
            SimVec3 toTarget = (targetPos - unitPos).Flat();
            float dist = toTarget.Magnitude;
            if (float.IsNaN(dist) || dist < 6f) return targetPos;

            SimVec3 fwd = toTarget / dist;
            // Perpendicular right vector in XZ plane: (fwd.Z, 0, -fwd.X)
            SimVec3 right = new SimVec3(fwd.Z, 0f, -fwd.X);
            float side = role == FireteamRole.FlankLeft ? -1f : (role == FireteamRole.FlankRight ? 1f : 0f);
            if (side == 0f) return targetPos;

            float safeOffset = float.IsNaN(flankOffsetMeters) ? 24f : Math.Max(0f, flankOffsetMeters);
            float lateral = Math.Min(safeOffset, dist * 0.48f);
            float forwardFrac = dist < 14f ? 0.56f : 0.62f;
            SimVec3 wp = unitPos + fwd * (dist * forwardFrac) + right * (lateral * side);
            wp.Y = SimMath.Lerp(unitPos.Y, targetPos.Y, forwardFrac);
            return wp;
        }

        /// <summary>
        /// Computes killzone penalty at a candidate position from recent friendly casualties.
        /// Prevents bots from walking single-file into the exact same machine-gun killzone!
        /// </summary>
        public static float KillzonePenalty(SimVec3 pos, IList<KillzoneEntry> killzones, float now, float memorySeconds = 45f)
        {
            if (killzones == null || killzones.Count == 0 || memorySeconds <= 0f || float.IsNaN(now)) return 0f;
            float penalty = 0f;
            for (int i = 0; i < killzones.Count; i++)
            {
                KillzoneEntry kz = killzones[i];
                if (float.IsNaN(kz.DangerWeight) || kz.DangerWeight <= 0f) continue;
                float age = now - kz.Timestamp;
                if (age < 0f || age > memorySeconds) continue;
                float d = SimVec3.FlatDistance(pos, kz.Position);
                if (d < 12f)
                {
                    float freshness = 1f - age / memorySeconds;
                    float prox = 1f - d / 12f;
                    penalty += kz.DangerWeight * freshness * prox * 18f;
                }
            }
            return Math.Min(45f, penalty);
        }

        /// <summary>
        /// Scores cover candidates (lower = better). Accounts for:
        /// - Protection arc against threat (rejects degenerate zero-facing covers)
        /// - Signed flanking side bonus (FlankLeft vs FlankRight actually diverge to opposite sides!)
        /// - High ground elevation bonus (hills/trenches)
        /// - Distance, medic/overwatch standoff safety & approach toward objective
        /// - Avoiding crowded cover and recent killzones
        /// </summary>
        public static int ChooseBestCover(
            SimVec3 unitPos,
            SimVec3 threatPos,
            SimVec3 objectivePos,
            FireteamRole role,
            float maxRadius,
            IList<CoverCandidate> candidates,
            IList<KillzoneEntry> killzones,
            float now)
        {
            if (candidates == null || candidates.Count == 0 || maxRadius <= 0f || float.IsNaN(maxRadius))
                return -1;

            int bestIndex = -1;
            float bestScore = float.MaxValue;
            SimVec3 toThreatFromUnit = (threatPos - unitPos).FlatNormalized();
            SimVec3 rightOfUnit = new SimVec3(toThreatFromUnit.Z, 0f, -toThreatFromUnit.X);
            float curObjDist = SimVec3.FlatDistance(unitPos, objectivePos);

            for (int i = 0; i < candidates.Count; i++)
            {
                CoverCandidate c = candidates[i];
                if (c.OccupiedByOther || c.Crowded) continue;
                if (c.Facing.FlatSqrMagnitude < 1e-6f) continue;

                float dist = SimVec3.FlatDistance(unitPos, c.Position);
                if (dist > maxRadius) continue;

                SimVec3 coverToThreat = (threatPos - c.Position).Flat();
                if (coverToThreat.Magnitude < 3.5f) continue;

                float angleToFacing = SimVec3.FlatAngleDeg(c.Facing, coverToThreat);
                bool protects = angleToFacing < c.ArcDeg;
                if (!protects) continue;

                float score = dist * 0.85f;

                // Moving toward enemy in open penalty for overwatch & support medics
                if (dist > 0.8f)
                {
                    float forwardDot = SimVec3.Dot((c.Position - unitPos).FlatNormalized(), toThreatFromUnit);
                    if (forwardDot > 0.3f && (role == FireteamRole.BaseOfFire || role == FireteamRole.SupportMedic))
                        score += forwardDot * (role == FireteamRole.SupportMedic ? 7.5f : 5f);
                }

                // Tall cover slight survival edge for overwatch & medics
                if (!c.Low && (role == FireteamRole.SupportMedic || role == FireteamRole.BaseOfFire))
                    score -= 0.75f;

                // Objective progress bonus for attackers
                float newObjDist = SimVec3.FlatDistance(c.Position, objectivePos);
                if (role == FireteamRole.AssaultCap || role == FireteamRole.FlankLeft || role == FireteamRole.FlankRight)
                {
                    score += (newObjDist - curObjDist) * 0.45f;
                }

                // Signed flank angle reward: FlankLeft prefers left flank, FlankRight prefers right flank
                if (role == FireteamRole.FlankLeft || role == FireteamRole.FlankRight)
                {
                    float expectedSide = role == FireteamRole.FlankLeft ? -1f : 1f;
                    float lateralDot = SimVec3.Dot((c.Position - unitPos).Flat(), rightOfUnit);
                    float flankAngle = SimVec3.FlatAngleDeg(c.Position - threatPos, unitPos - threatPos);
                    if (lateralDot * expectedSide > 0.25f)
                        score -= Math.Min(flankAngle, 65f) * 0.28f;
                    else if (lateralDot * expectedSide < -0.25f)
                        score += Math.Min(flankAngle, 45f) * 0.14f;
                }

                // High ground bonus (hills / trench parapets)
                float elevDelta = c.Position.Y - unitPos.Y;
                score -= SimMath.Clamp(elevDelta, -3f, 6f) * 1.4f;

                // Protection center bonus (better centered behind cover arc)
                score += (angleToFacing / Math.Max(15f, c.ArcDeg)) * 3.5f;

                // Killzone avoidance
                score += KillzonePenalty(c.Position, killzones, now);

                if (score < bestScore)
                {
                    bestScore = score;
                    bestIndex = c.Index;
                }
            }

            return bestIndex;
        }

        /// <summary>
        /// Fixes capture-point stalling: chooses best target point to attack, breaks deadlocks early
        /// (>25s stuck instead of vanilla 120s), accounts for active defenders on point, and avoids null crashes.
        /// </summary>
        public static int ChooseCapturePriority(int team, SimVec3 teamCenter, IList<CapturePointState> points)
        {
            if (points == null || points.Count == 0) return -1;

            int bestIdx = -1;
            float bestScore = float.MaxValue;

            for (int i = 0; i < points.Count; i++)
            {
                CapturePointState p = points[i];
                if (p.Owner == team) continue;

                float dist = SimVec3.FlatDistance(teamCenter, p.Position);
                float score = dist;
                // Prefer neutral points and weakly defended points
                if (p.Owner >= 0) score += 22f;
                if (p.HomeBase) score += 55f;
                score += p.NearbyEnemies * 14f;
                // Account for active enemy garrison inside the capture zone itself
                int netEnemyOnPoint = Math.Max(0, p.EnemyPresent - p.FriendlyPresent);
                score += netEnemyOnPoint * 10f;
                // Big bonus if we already have soldiers contesting/capping it!
                if (p.FriendlyPresent > 0) score -= 35f;
                // Break stalemate quickly if stalled for >25s!
                if (p.StuckSeconds > 25f) score += (p.StuckSeconds - 25f) * 1.8f;

                if (score < bestScore)
                {
                    bestScore = score;
                    bestIdx = p.Index;
                }
            }

            return bestIdx;
        }

        /// <summary>
        /// Returns an interior push position strictly INSIDE a capture zone (even for small CQB radii)
        /// spread by golden angle so bots actually enter and flip the flag instead of halting outside the ring.
        /// </summary>
        public static SimVec3 ComputeCaptureInteriorSlot(SimVec3 pointCenter, float radius, int soldierSlotIndex)
        {
            if (float.IsNaN(radius) || radius <= 0.05f) return pointCenter;

            int slot = ((soldierSlotIndex % 3) + 3) % 3;
            float desired = radius * (0.30f + slot * 0.16f);
            float minR = Math.Min(1.2f, radius * 0.50f);
            float maxR = Math.Max(minR, radius * 0.72f);
            float r = SimMath.Clamp(desired, minR, maxR);
            float angle = soldierSlotIndex * 2.399963f; // Golden angle spread
            return new SimVec3(
                pointCenter.X + (float)Math.Cos(angle) * r,
                pointCenter.Y,
                pointCenter.Z + (float)Math.Sin(angle) * r);
        }
    }
}
