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

    public enum SquadPlanKind
    {
        FlankEnvelopment = 0,  // Pin enemy front while FlankLeft / FlankRight wrap wings
        BaitAndAmbush = 1,     // Tight cover/corner ambush luring enemy into crossfire
        SuppressAndBreach = 2, // BaseOfFire pins while AssaultCap breaches with grenades
        PhasedWithdrawal = 3   // Bounding retreat to fallback line under heavy losses/low morale
    }

    public enum BoundingOverwatchPhase
    {
        FreeMove = 0,
        MoveBound = 1,
        HoldAndCover = 2
    }

    public struct SquadPlanState
    {
        public bool Initialized;
        public SquadPlanKind Plan;
        public float ChosenAtSec;
        public float HoldUntilSec;
        public int ActingCommanderId;
        public int ActingMedicId;
        public float BoundCycleStartSec;
        public bool OverwatchMovesFirst;

        public void Reset()
        {
            Initialized = false;
            Plan = SquadPlanKind.FlankEnvelopment;
            ChosenAtSec = -100f;
            HoldUntilSec = -100f;
            ActingCommanderId = 0;
            ActingMedicId = 0;
            BoundCycleStartSec = 0f;
            OverwatchMovesFirst = false;
        }
    }

    public struct SquadMemberBrief
    {
        public int MemberId;
        public bool IsNominalCommander;
        public bool IsNominalMedic;
        public bool IsHeavyOrSniper;
        public float Discipline;
        public float Courage;
        public float Empathy;
        public int PreferredPeekSide; // -1 left, +1 right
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
                && !float.IsNaN(nowSec) && !float.IsInfinity(nowSec)
                && !float.IsNaN(IssuedAtSec) && !float.IsInfinity(IssuedAtSec)
                && !float.IsNaN(ExpiresAtSec) && !float.IsInfinity(ExpiresAtSec)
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

    public struct BoundingOverwatchPhaseInfo
    {
        public BoundingOverwatchPhase RecommendedPhase;
        public bool CanMoveBound;
        public float RecommendedDurationSec;
        public float ExposureRisk01;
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

        public static string SquadPlanNameRu(SquadPlanKind plan)
        {
            switch (plan)
            {
                case SquadPlanKind.BaitAndAmbush: return "Засада и приманка";
                case SquadPlanKind.SuppressAndBreach: return "Подавление и прорыв";
                case SquadPlanKind.PhasedWithdrawal: return "Отход перекатами";
                default: return "Фланговый охват";
            }
        }

        /// <summary>
        /// Commander-level squad tactical plan selection with 14-22s hysteresis and emergency withdrawal override.
        /// </summary>
        public static SquadPlanKind SelectSquadPlan(
            ref SquadPlanState state,
            int friendlyAlive,
            int knownEnemies,
            float avgMorale,
            float casualtyRatio01,
            bool isCloseQuarters,
            float nowSec,
            int teamSeed)
        {
            nowSec = SimMath.Sanitize(nowSec);
            avgMorale = SimMath.Sanitize(avgMorale);
            casualtyRatio01 = SimMath.Clamp01(SimMath.Sanitize(casualtyRatio01));

            bool severeCollapse = (avgMorale < 38f && friendlyAlive > 0 && knownEnemies > friendlyAlive)
                || (casualtyRatio01 >= 0.58f && avgMorale < 48f && knownEnemies >= 2);

            if (state.Initialized && nowSec < state.HoldUntilSec && !severeCollapse)
            {
                return state.Plan;
            }

            SquadPlanKind chosen;
            if (severeCollapse)
            {
                chosen = SquadPlanKind.PhasedWithdrawal;
            }
            else if (knownEnemies <= 0)
            {
                chosen = isCloseQuarters ? SquadPlanKind.SuppressAndBreach : SquadPlanKind.FlankEnvelopment;
            }
            else
            {
                float ratio = (friendlyAlive + 0.5f) / Math.Max(1f, knownEnemies);
                uint h = (uint)(teamSeed * 1664525 + (int)(Math.Max(0f, nowSec) * 0.08f) * 1013904223);
                h ^= h >> 15;
                float roll = (h & 0xFFu) / 255f;

                if (ratio < 0.72f && avgMorale >= 42f)
                {
                    chosen = roll < 0.72f ? SquadPlanKind.BaitAndAmbush : SquadPlanKind.PhasedWithdrawal;
                }
                else if (isCloseQuarters)
                {
                    chosen = roll < 0.58f ? SquadPlanKind.SuppressAndBreach
                        : (roll < 0.82f ? SquadPlanKind.BaitAndAmbush : SquadPlanKind.FlankEnvelopment);
                }
                else if (ratio >= 1.25f)
                {
                    chosen = roll < 0.55f ? SquadPlanKind.FlankEnvelopment : SquadPlanKind.SuppressAndBreach;
                }
                else
                {
                    chosen = roll < 0.45f ? SquadPlanKind.FlankEnvelopment
                        : (roll < 0.75f ? SquadPlanKind.SuppressAndBreach : SquadPlanKind.BaitAndAmbush);
                }
            }

            state.Initialized = true;
            state.Plan = chosen;
            state.ChosenAtSec = nowSec;
            state.HoldUntilSec = nowSec + (severeCollapse ? 12f : 18f);
            if (state.BoundCycleStartSec <= 0f) state.BoundCycleStartSec = nowSec;
            return chosen;
        }

        /// <summary>
        /// Dynamically assigns squad roles among living members:
        /// - Reassigns Acting Commander if nominal commander died (highest Discipline + Courage)
        /// - Reassigns Acting Field Medic if nominal medic died (highest Empathy non-heavy, when squad >= 4)
        /// - Honors each soldier's PreferredPeekSide (-1 left / +1 right) and active SquadPlanKind!
        /// </summary>
        public static void AssignDynamicSquadRoles(
            IList<SquadMemberBrief> aliveMembers,
            ref SquadPlanState plan,
            IList<FireteamRole> outRoles)
        {
            if (outRoles == null) return;
            outRoles.Clear();
            if (aliveMembers == null || aliveMembers.Count == 0)
            {
                plan.ActingCommanderId = 0;
                plan.ActingMedicId = 0;
                return;
            }

            int n = aliveMembers.Count;
            int cmdIdx = -1;
            int medIdx = -1;
            float bestCmdScore = -1f;
            float bestMedScore = -1f;

            for (int i = 0; i < n; i++)
            {
                SquadMemberBrief m = aliveMembers[i];
                if (m.IsNominalCommander) { cmdIdx = i; bestCmdScore = 999f; }
                else if (bestCmdScore < 999f)
                {
                    float cs = m.Discipline * 0.60f + m.Courage * 0.40f;
                    if (cs > bestCmdScore) { bestCmdScore = cs; cmdIdx = i; }
                }

                if (m.IsNominalMedic) { medIdx = i; bestMedScore = 999f; }
                else if (bestMedScore < 999f && n >= 4 && !m.IsHeavyOrSniper && !m.IsNominalCommander)
                {
                    if (m.Empathy > bestMedScore) { bestMedScore = m.Empathy; medIdx = i; }
                }
            }

            if (medIdx == cmdIdx && n >= 4)
            {
                // Keep commander distinct from acting field medic when squad has enough bodies
                int altMed = -1;
                float altScore = -1f;
                for (int i = 0; i < n; i++)
                {
                    if (i == cmdIdx) continue;
                    SquadMemberBrief m = aliveMembers[i];
                    if (m.IsHeavyOrSniper) continue;
                    if (m.Empathy > altScore) { altScore = m.Empathy; altMed = i; }
                }
                if (altMed >= 0) medIdx = altMed;
            }

            plan.ActingCommanderId = cmdIdx >= 0 ? aliveMembers[cmdIdx].MemberId : 0;
            plan.ActingMedicId = medIdx >= 0 ? aliveMembers[medIdx].MemberId : 0;

            int leftFlankers = 0;
            int rightFlankers = 0;
            int overwatchCount = 0;
            int assaultCount = 0;

            for (int i = 0; i < n; i++)
            {
                SquadMemberBrief m = aliveMembers[i];
                if (i == medIdx)
                {
                    outRoles.Add(FireteamRole.SupportMedic);
                    continue;
                }
                if (m.IsHeavyOrSniper)
                {
                    outRoles.Add(FireteamRole.BaseOfFire);
                    overwatchCount++;
                    continue;
                }
                if (n <= 2)
                {
                    outRoles.Add(FireteamRole.AssaultCap);
                    assaultCount++;
                    continue;
                }

                FireteamRole role;
                switch (plan.Plan)
                {
                    case SquadPlanKind.BaitAndAmbush:
                        // Mostly tight BaseOfFire ambushers + 1-2 flankers to spring trap
                        if (overwatchCount <= assaultCount + leftFlankers + rightFlankers)
                        {
                            role = FireteamRole.BaseOfFire;
                            overwatchCount++;
                        }
                        else if (m.PreferredPeekSide < 0 ? leftFlankers <= rightFlankers : rightFlankers > leftFlankers)
                        {
                            role = FireteamRole.FlankLeft;
                            leftFlankers++;
                        }
                        else
                        {
                            role = FireteamRole.FlankRight;
                            rightFlankers++;
                        }
                        break;

                    case SquadPlanKind.SuppressAndBreach:
                        // Half lay suppression, half breach AssaultCap
                        if (overwatchCount < Math.Max(1, n / 3))
                        {
                            role = FireteamRole.BaseOfFire;
                            overwatchCount++;
                        }
                        else
                        {
                            role = FireteamRole.AssaultCap;
                            assaultCount++;
                        }
                        break;

                    case SquadPlanKind.PhasedWithdrawal:
                        // Alternate BaseOfFire (rear guard) and AssaultCap (bounding back)
                        if (overwatchCount <= assaultCount)
                        {
                            role = FireteamRole.BaseOfFire;
                            overwatchCount++;
                        }
                        else
                        {
                            role = FireteamRole.AssaultCap;
                            assaultCount++;
                        }
                        break;

                    default: // FlankEnvelopment
                        if (overwatchCount == 0)
                        {
                            role = FireteamRole.BaseOfFire;
                            overwatchCount++;
                        }
                        else if (leftFlankers + rightFlankers < Math.Max(2, n / 2))
                        {
                            bool pickLeft = m.PreferredPeekSide < 0 ? (leftFlankers <= rightFlankers) : (leftFlankers < rightFlankers);
                            if (pickLeft) { role = FireteamRole.FlankLeft; leftFlankers++; }
                            else { role = FireteamRole.FlankRight; rightFlankers++; }
                        }
                        else if (assaultCount <= overwatchCount)
                        {
                            role = FireteamRole.AssaultCap;
                            assaultCount++;
                        }
                        else
                        {
                            role = FireteamRole.BaseOfFire;
                            overwatchCount++;
                        }
                        break;
                }
                outRoles.Add(role);
            }
        }

        /// <summary>
        /// Bounding Overwatch ("перекаты"): alternates cover &amp; movement every 5.5s between
        /// BaseOfFire (Element A) and Assault/Flankers (Element B) during active maneuvers.
        /// </summary>
        public static BoundingOverwatchPhase EvaluateBoundingOverwatch(FireteamRole role, in SquadPlanState plan, float nowSec)
        {
            if (role == FireteamRole.SupportMedic) return BoundingOverwatchPhase.FreeMove;
            if (plan.Plan == SquadPlanKind.BaitAndAmbush)
            {
                return role == FireteamRole.BaseOfFire ? BoundingOverwatchPhase.HoldAndCover : BoundingOverwatchPhase.FreeMove;
            }
            nowSec = SimMath.Sanitize(nowSec);
            float startSec = (float.IsNaN(plan.BoundCycleStartSec) || float.IsInfinity(plan.BoundCycleStartSec)) ? 0f : plan.BoundCycleStartSec;
            float elapsed = Math.Max(0f, nowSec - startSec);
            int halfCycle = (int)(elapsed / 5.5f);
            bool elementAMoves = ((halfCycle & 1) == 0) ? plan.OverwatchMovesFirst : !plan.OverwatchMovesFirst;
            bool isElementA = role == FireteamRole.BaseOfFire;
            return (isElementA == elementAMoves) ? BoundingOverwatchPhase.MoveBound : BoundingOverwatchPhase.HoldAndCover;
        }

        public static bool ShouldSwitchSquadOrder(
            PlayerSquadOrderKind currentOrder, PlayerSquadOrderKind proposedOrder,
            float elapsedSinceSwitchSec, float currentPriority01, float proposedPriority01,
            bool isEmergency, bool isCloseQuarters)
        {
            if (currentOrder == proposedOrder) return false;
            if (isEmergency) return true;
            float elapsed = (float.IsNaN(elapsedSinceSwitchSec) || float.IsInfinity(elapsedSinceSwitchSec)) ? 0f : Math.Max(0f, elapsedSinceSwitchSec);
            float curP = (float.IsNaN(currentPriority01) || float.IsInfinity(currentPriority01)) ? 0f : SimMath.Clamp01(currentPriority01);
            float propP = (float.IsNaN(proposedPriority01) || float.IsInfinity(proposedPriority01)) ? 0f : SimMath.Clamp01(proposedPriority01);
            float minCd = isCloseQuarters ? 3.2f : 2.0f;
            if (elapsed < minCd) return propP >= curP + 0.45f;
            return propP >= curP + (isCloseQuarters ? 0.14f : 0.10f);
        }

        public static BoundingOverwatchPhaseInfo EvaluateSafeBoundingWindow(
            FireteamRole role, in SquadPlanState plan, float nowSec,
            float allySuppressingFire01, float incomingSuppression01, bool targetInCover, bool isCloseQuarters)
        {
            float allyFire = (float.IsNaN(allySuppressingFire01) || float.IsInfinity(allySuppressingFire01)) ? 0f : SimMath.Clamp01(allySuppressingFire01);
            float inSup = (float.IsNaN(incomingSuppression01) || float.IsInfinity(incomingSuppression01)) ? 0f : SimMath.Clamp01(incomingSuppression01);
            float risk = SimMath.Clamp01(inSup * (isCloseQuarters ? 0.72f : 0.90f) - allyFire * 0.42f - (targetInCover ? 0.14f : 0f));
            BoundingOverwatchPhase basePhase = EvaluateBoundingOverwatch(role, in plan, nowSec);
            if (role == FireteamRole.SupportMedic)
            {
                bool safe = inSup < 0.80f || allyFire >= 0.40f;
                return new BoundingOverwatchPhaseInfo { RecommendedPhase = safe ? BoundingOverwatchPhase.FreeMove : BoundingOverwatchPhase.HoldAndCover, CanMoveBound = safe, RecommendedDurationSec = safe ? (isCloseQuarters ? 2.4f : 3.6f) : 0f, ExposureRisk01 = risk };
            }
            if (basePhase == BoundingOverwatchPhase.HoldAndCover)
                return new BoundingOverwatchPhaseInfo { RecommendedPhase = BoundingOverwatchPhase.HoldAndCover, CanMoveBound = false, RecommendedDurationSec = 0f, ExposureRisk01 = risk };
            bool canMove = !(inSup >= 0.75f && allyFire < 0.35f) && risk <= (isCloseQuarters ? 0.58f : 0.52f);
            float dur = canMove ? SimMath.Clamp((isCloseQuarters ? 3.2f : 5.2f) - risk * 1.4f + allyFire * 0.6f, 2.0f, 5.5f) : 0f;
            return new BoundingOverwatchPhaseInfo { RecommendedPhase = canMove ? basePhase : BoundingOverwatchPhase.HoldAndCover, CanMoveBound = canMove, RecommendedDurationSec = dur, ExposureRisk01 = risk };
        }

        /// <summary>
        /// Realistic command propagation delay (0.25..1.15s) scaled by distance from commander so
        /// squad plans &amp; orders ripple organically across a unit instead of snapping on 1 frame.
        /// </summary>
        public static float ComputeOrderPropagationDelaySec(float distToCommanderM, float discipline01, int seed)
        {
            float d = SimMath.Clamp(SimMath.Sanitize(distToCommanderM), 0f, 80f);
            float disc = SimMath.Clamp01(SimMath.Sanitize(discipline01));
            uint h = (uint)(seed * 747796405 + 2891336453u);
            float jitter = ((h >> 16) & 0xFFu) / 255f * 0.16f;
            float delay = 0.22f + (d / 48f) * 0.65f + (1f - disc) * 0.18f + jitter;
            return SimMath.Clamp(delay, 0.22f, 1.25f);
        }

        /// <summary>
        /// Computes a flanking staging waypoint orthogonal to the line from unitPos to targetPos.
        /// Supports both outdoor engagements and close CQB swings (>= 6m), preserving slope/floor Y elevation.
        /// </summary>
        public static SimVec3 ComputeFlankWaypoint(SimVec3 unitPos, SimVec3 targetPos, FireteamRole role, float flankOffsetMeters = 24f)
        {
            unitPos = new SimVec3(SimMath.Sanitize(unitPos.X), SimMath.Sanitize(unitPos.Y), SimMath.Sanitize(unitPos.Z));
            targetPos = new SimVec3(SimMath.Sanitize(targetPos.X), SimMath.Sanitize(targetPos.Y), SimMath.Sanitize(targetPos.Z));
            flankOffsetMeters = SimMath.Sanitize(flankOffsetMeters);
            SimVec3 toTarget = (targetPos - unitPos).Flat();
            float dist = toTarget.Magnitude;
            if (float.IsNaN(dist) || float.IsInfinity(dist) || dist < 6f) return targetPos;

            SimVec3 fwd = toTarget / dist;
            // Perpendicular right vector in XZ plane: (fwd.Z, 0, -fwd.X)
            SimVec3 right = new SimVec3(fwd.Z, 0f, -fwd.X);
            float side = role == FireteamRole.FlankLeft ? -1f : (role == FireteamRole.FlankRight ? 1f : 0f);
            if (side == 0f) return targetPos;

            float safeOffset = (float.IsNaN(flankOffsetMeters) || float.IsInfinity(flankOffsetMeters)) ? 24f : Math.Max(0f, flankOffsetMeters);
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
            if (killzones == null || killzones.Count == 0 || float.IsNaN(memorySeconds) || float.IsInfinity(memorySeconds) || memorySeconds <= 0f || float.IsNaN(now) || float.IsInfinity(now)) return 0f;
            float penalty = 0f;
            for (int i = 0; i < killzones.Count; i++)
            {
                KillzoneEntry kz = killzones[i];
                if (float.IsNaN(kz.DangerWeight) || float.IsInfinity(kz.DangerWeight) || kz.DangerWeight <= 0f) continue;
                if (float.IsNaN(kz.Timestamp) || float.IsInfinity(kz.Timestamp)) continue;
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
            if (candidates == null || candidates.Count == 0 || maxRadius <= 0f || float.IsNaN(maxRadius) || float.IsInfinity(maxRadius))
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
            pointCenter = new SimVec3(SimMath.Sanitize(pointCenter.X), SimMath.Sanitize(pointCenter.Y), SimMath.Sanitize(pointCenter.Z));
            if (float.IsNaN(radius) || float.IsInfinity(radius) || radius <= 0.05f) return pointCenter;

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
            float safeNow = (float.IsNaN(nowSec) || float.IsInfinity(nowSec)) ? 0f : nowSec;
            float safeRadius = (float.IsNaN(captureRadiusM) || float.IsInfinity(captureRadiusM)) ? 24f : SimMath.Clamp(captureRadiusM, 4f, 40f);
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

            float ttl = (float.IsNaN(ttlSeconds) || float.IsInfinity(ttlSeconds) || ttlSeconds <= 0f)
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
            if (float.IsNaN(d) || float.IsInfinity(d) || float.IsNaN(order.CaptureRadiusM) || float.IsInfinity(order.CaptureRadiusM) || d >= order.CaptureRadiusM)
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
