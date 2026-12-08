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

            int slot = indexInSquad % 5;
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
        /// Computes a flanking staging waypoint orthogonal to the line from teamCenter to targetPos.
        /// Ensures left/right flanking teams actually envelop enemy positions instead of marching straight in.
        /// </summary>
        public static SimVec3 ComputeFlankWaypoint(SimVec3 unitPos, SimVec3 targetPos, FireteamRole role, float flankOffsetMeters = 24f)
        {
            SimVec3 toTarget = (targetPos - unitPos).Flat();
            float dist = toTarget.Magnitude;
            if (dist < 10f) return targetPos;

            SimVec3 fwd = toTarget / dist;
            // Perpendicular right vector in XZ plane: (fwd.Z, 0, -fwd.X)
            SimVec3 right = new SimVec3(fwd.Z, 0f, -fwd.X);
            float side = role == FireteamRole.FlankLeft ? -1f : (role == FireteamRole.FlankRight ? 1f : 0f);
            if (side == 0f) return targetPos;

            float lateral = Math.Min(flankOffsetMeters, dist * 0.48f);
            float forwardFrac = SimMath.Clamp(0.62f, 0.45f, 0.78f);
            return unitPos + fwd * (dist * forwardFrac) + right * (lateral * side);
        }

        /// <summary>
        /// Computes killzone penalty at a candidate position from recent friendly casualties.
        /// Prevents bots from walking single-file into the exact same machine-gun killzone!
        /// </summary>
        public static float KillzonePenalty(SimVec3 pos, IList<KillzoneEntry> killzones, float now, float memorySeconds = 45f)
        {
            if (killzones == null || killzones.Count == 0) return 0f;
            float penalty = 0f;
            for (int i = 0; i < killzones.Count; i++)
            {
                KillzoneEntry kz = killzones[i];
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
        /// - Protection arc against threat
        /// - Flanking angle bonus for flankers
        /// - High ground elevation bonus (hills/trenches)
        /// - Distance & approach toward objective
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
            int bestIndex = -1;
            float bestScore = float.MaxValue;
            SimVec3 toThreatFromUnit = (threatPos - unitPos).FlatNormalized();
            float curObjDist = SimVec3.FlatDistance(unitPos, objectivePos);

            for (int i = 0; i < candidates.Count; i++)
            {
                CoverCandidate c = candidates[i];
                if (c.OccupiedByOther || c.Crowded) continue;

                float dist = SimVec3.FlatDistance(unitPos, c.Position);
                if (dist > maxRadius) continue;

                SimVec3 coverToThreat = (threatPos - c.Position).Flat();
                if (coverToThreat.Magnitude < 3.5f) continue;

                float angleToFacing = SimVec3.FlatAngleDeg(c.Facing, coverToThreat);
                bool protects = angleToFacing < c.ArcDeg;
                if (!protects) continue;

                float score = dist * 0.85f;

                // Moving toward enemy in open penalty
                if (dist > 0.8f)
                {
                    float forwardDot = SimVec3.Dot((c.Position - unitPos).FlatNormalized(), toThreatFromUnit);
                    if (forwardDot > 0.3f && role == FireteamRole.BaseOfFire)
                        score += forwardDot * 5f;
                }

                // Objective progress bonus for attackers
                float newObjDist = SimVec3.FlatDistance(c.Position, objectivePos);
                if (role == FireteamRole.AssaultCap || role == FireteamRole.FlankLeft || role == FireteamRole.FlankRight)
                {
                    score += (newObjDist - curObjDist) * 0.45f;
                }

                // Flank angle reward for flankers (prefer covers that open a 25..75 deg angle on the threat)
                if (role == FireteamRole.FlankLeft || role == FireteamRole.FlankRight)
                {
                    float flankAngle = SimVec3.FlatAngleDeg(c.Position - threatPos, unitPos - threatPos);
                    score -= Math.Min(flankAngle, 65f) * 0.28f;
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
        /// (>25s stuck instead of vanilla 120s), and computes a target point strictly INSIDE cap radius.
        /// </summary>
        public static int ChooseCapturePriority(int team, SimVec3 teamCenter, IList<CapturePointState> points)
        {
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
        /// Returns an interior push position inside a capture zone (at 35-65% radius) spread by soldier index
        /// so bots actually enter and flip the flag instead of halting outside the ring.
        /// </summary>
        public static SimVec3 ComputeCaptureInteriorSlot(SimVec3 pointCenter, float radius, int soldierSlotIndex)
        {
            float r = Math.Max(1.2f, radius * (0.30f + (soldierSlotIndex % 3) * 0.16f));
            float angle = soldierSlotIndex * 2.399963f; // Golden angle spread
            return new SimVec3(
                pointCenter.X + (float)Math.Cos(angle) * r,
                pointCenter.Y,
                pointCenter.Z + (float)Math.Sin(angle) * r);
        }
    }
}
