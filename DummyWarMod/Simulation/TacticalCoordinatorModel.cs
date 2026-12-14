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

    public enum PlayerSquadOrderKind
    {
        FreeRoam = 0,
        FollowMe = 1,
        HoldSector = 2,
        SuppressPoint = 3,
        FlankPoint = 4
    }

    public struct PlayerSquadOrder
    {
        public PlayerSquadOrderKind Kind;
        public SimVec3 TargetPos;
        public SimVec3 IssuerPos;
        public float IssuedAtSec;
        public float ExpiresAtSec;
        public float CaptureRadiusM;
        public int MaxUnits;

        public bool IsActive(float nowSec)
        {
            nowSec = SimMath.Sanitize(nowSec);
            return Kind != PlayerSquadOrderKind.FreeRoam
                && !float.IsNaN(nowSec)
                && !float.IsNaN(IssuedAtSec)
                && !float.IsNaN(ExpiresAtSec)
                && nowSec >= IssuedAtSec
                && nowSec < ExpiresAtSec;
        }

        public float RemainingSeconds(float nowSec)
        {
            nowSec = SimMath.Sanitize(nowSec);
            return IsActive(nowSec) ? (ExpiresAtSec - nowSec) : 0f;
        }
    }

    public struct SquadOrderCandidate
    {
        public int UnitId;
        public SimVec3 Position;
        public bool Alive;
        public bool IsPlayerControlled;
        public bool IsCaptive;
        public bool IsBusyMedic;
        public bool IsPanicked;
        public bool Armed;
        public float Morale;
    }

    public struct SquadOrderAssignment
    {
        public int UnitId;
        public int SlotIndex;
        public FireteamRole AssignedRole;
        public SimVec3 AssignedGoal;
        public float DistanceToIssuerM;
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
            flankOffsetMeters = SimMath.Sanitize(flankOffsetMeters);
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

        /// <summary>
        /// Creates a validated player squad tactical order (IDEA-001) with realistic TTL (18-30s),
        /// default 24m capture radius, and 2-6 unit cap. FreeRoam produces an immediately inactive cancellation order.
        /// </summary>
        public static PlayerSquadOrder CreatePlayerSquadOrder(
            PlayerSquadOrderKind kind,
            SimVec3 issuerPos,
            SimVec3 targetPos,
            float nowSec,
            float ttlSeconds = 0f,
            float captureRadiusM = 24f,
            int maxUnits = 6)
        {
            float safeNow = float.IsNaN(nowSec) ? 0f : nowSec;
            float safeRadius = float.IsNaN(captureRadiusM) ? 24f : SimMath.Clamp(captureRadiusM, 4f, 40f);
            int safeMax = SimMath.Clamp(maxUnits, 1, 6);

            if (kind == PlayerSquadOrderKind.FreeRoam)
            {
                return new PlayerSquadOrder
                {
                    Kind = PlayerSquadOrderKind.FreeRoam,
                    IssuerPos = issuerPos,
                    TargetPos = issuerPos,
                    IssuedAtSec = safeNow,
                    ExpiresAtSec = safeNow,
                    CaptureRadiusM = safeRadius,
                    MaxUnits = safeMax
                };
            }

            float defaultTtl;
            switch (kind)
            {
                case PlayerSquadOrderKind.HoldSector: defaultTtl = 30f; break;
                case PlayerSquadOrderKind.FollowMe: defaultTtl = 24f; break;
                case PlayerSquadOrderKind.FlankPoint: defaultTtl = 22f; break;
                case PlayerSquadOrderKind.SuppressPoint: defaultTtl = 18f; break;
                default: defaultTtl = 22f; break;
            }

            float ttl = (float.IsNaN(ttlSeconds) || ttlSeconds <= 0f)
                ? defaultTtl
                : SimMath.Clamp(ttlSeconds, 18f, 30f);

            SimVec3 effectiveTarget = kind == PlayerSquadOrderKind.FollowMe ? issuerPos : targetPos;
            return new PlayerSquadOrder
            {
                Kind = kind,
                IssuerPos = issuerPos,
                TargetPos = effectiveTarget,
                IssuedAtSec = safeNow,
                ExpiresAtSec = safeNow + ttl,
                CaptureRadiusM = safeRadius,
                MaxUnits = safeMax
            };
        }

        public static string PlayerOrderNameRu(PlayerSquadOrderKind kind)
        {
            switch (kind)
            {
                case PlayerSquadOrderKind.FollowMe: return "За мной";
                case PlayerSquadOrderKind.HoldSector: return "Держать сектор";
                case PlayerSquadOrderKind.SuppressPoint: return "Подавить точку";
                case PlayerSquadOrderKind.FlankPoint: return "Фланг / Штурм";
                default: return "Вольно";
            }
        }

        /// <summary>
        /// Checks whether an individual ally can accept or continue executing a player squad order.
        /// Strictly filters out dead, player-controlled, captive, panicked, or busy medics (CASEVAC/treating),
        /// and requires an armed weapon for offensive Suppress/Flank orders.
        /// </summary>
        public static bool IsEligibleForPlayerOrder(
            in SquadOrderCandidate candidate,
            in PlayerSquadOrder order,
            float nowSec,
            out float distanceToIssuerM)
        {
            if (float.IsNaN(nowSec) || float.IsInfinity(nowSec)) nowSec = 0f;
            nowSec = SimMath.Sanitize(nowSec);
            distanceToIssuerM = float.MaxValue;
            if (!order.IsActive(nowSec)) return false;
            if (!candidate.Alive || candidate.IsPlayerControlled || candidate.IsCaptive || candidate.IsBusyMedic || candidate.IsPanicked)
                return false;

            if ((order.Kind == PlayerSquadOrderKind.SuppressPoint || order.Kind == PlayerSquadOrderKind.FlankPoint) && !candidate.Armed)
                return false;

            float d = SimVec3.FlatDistance(candidate.Position, order.IssuerPos);
            if (float.IsNaN(d) || d >= order.CaptureRadiusM)
                return false;

            distanceToIssuerM = d;
            return true;
        }

        /// <summary>
        /// Zero-allocation selector: picks up to order.MaxUnits (2-6) nearest eligible allies within order.CaptureRadiusM (<24m),
        /// sorted by ascending distance from the player, and computes per-soldier role & non-overlapping tactical goal.
        /// </summary>
        public static int SelectAlliesForPlayerOrder(
            in PlayerSquadOrder order,
            float nowSec,
            IList<SquadOrderCandidate> candidates,
            IList<SquadOrderAssignment> results)
        {
            nowSec = SimMath.Sanitize(nowSec);
            if (results == null) return 0;
            results.Clear();
            if (candidates == null || candidates.Count == 0 || !order.IsActive(nowSec))
                return 0;

            int cap = SimMath.Clamp(order.MaxUnits, 1, 6);

            // Inline insertion-sort up to cap (<=6) nearest eligible allies with zero heap allocations
            for (int i = 0; i < candidates.Count; i++)
            {
                SquadOrderCandidate c = candidates[i];
                if (!IsEligibleForPlayerOrder(in c, in order, nowSec, out float dist))
                    continue;

                int insertAt = results.Count;
                for (int j = 0; j < results.Count; j++)
                {
                    if (dist < results[j].DistanceToIssuerM)
                    {
                        insertAt = j;
                        break;
                    }
                }

                if (insertAt >= cap) continue;

                var entry = new SquadOrderAssignment
                {
                    UnitId = c.UnitId,
                    SlotIndex = i, // temporarily holds candidate index to recover position after sorting
                    AssignedRole = FireteamRole.AssaultCap,
                    AssignedGoal = order.TargetPos,
                    DistanceToIssuerM = dist
                };

                if (results.Count < cap)
                {
                    results.Add(entry);
                }
                for (int k = results.Count - 1; k > insertAt; k--)
                {
                    results[k] = results[k - 1];
                }
                results[insertAt] = entry;
            }

            // Compute final slot indices, roles, and non-overlapping tactical goals
            for (int slot = 0; slot < results.Count; slot++)
            {
                SquadOrderAssignment a = results[slot];
                SimVec3 unitPos = candidates[a.SlotIndex].Position;
                a.SlotIndex = slot;

                switch (order.Kind)
                {
                    case PlayerSquadOrderKind.FollowMe:
                    {
                        a.AssignedRole = FireteamRole.AssaultCap;
                        float r = 2.6f + (slot % 3) * 0.85f;
                        float ang = slot * 2.399963f;
                        a.AssignedGoal = new SimVec3(
                            order.IssuerPos.X + (float)Math.Cos(ang) * r,
                            order.IssuerPos.Y,
                            order.IssuerPos.Z + (float)Math.Sin(ang) * r);
                        break;
                    }
                    case PlayerSquadOrderKind.HoldSector:
                    {
                        a.AssignedRole = FireteamRole.BaseOfFire;
                        float r = 2.4f + (slot % 3) * 1.15f;
                        float ang = slot * 2.399963f;
                        a.AssignedGoal = new SimVec3(
                            order.TargetPos.X + (float)Math.Cos(ang) * r,
                            order.TargetPos.Y,
                            order.TargetPos.Z + (float)Math.Sin(ang) * r);
                        break;
                    }
                    case PlayerSquadOrderKind.SuppressPoint:
                    {
                        a.AssignedRole = FireteamRole.BaseOfFire;
                        a.AssignedGoal = order.TargetPos;
                        break;
                    }
                    case PlayerSquadOrderKind.FlankPoint:
                    {
                        int pattern = slot % 3;
                        a.AssignedRole = pattern == 0
                            ? FireteamRole.FlankLeft
                            : (pattern == 1 ? FireteamRole.FlankRight : FireteamRole.AssaultCap);
                        if (a.AssignedRole == FireteamRole.FlankLeft || a.AssignedRole == FireteamRole.FlankRight)
                        {
                            float dTarget = SimVec3.FlatDistance(unitPos, order.TargetPos);
                            float flankOffset = dTarget < 24f ? 10f : 20f;
                            a.AssignedGoal = ComputeFlankWaypoint(unitPos, order.TargetPos, a.AssignedRole, flankOffset);
                        }
                        else
                        {
                            a.AssignedGoal = ComputeCaptureInteriorSlot(order.TargetPos, 4.5f, slot);
                        }
                        break;
                    }
                }

                results[slot] = a;
            }

            return results.Count;
        }
    }
}
