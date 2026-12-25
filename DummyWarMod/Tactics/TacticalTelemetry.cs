using System;
using System.Collections.Generic;
using System.Threading;
using DummyWarMod.Diagnostics;

namespace DummyWarMod.Tactics
{
    /// <summary>
    /// Thread-safe lightweight telemetry counters shared by TacticalCombatManager,
    /// TacticalPatches, OptimizationManager, and AI_TEST_LAB.
    /// </summary>
    public static class TacticalTelemetry
    {
        public static int SuppressionPinEvents;
        public static int MoralePanicEvents;
        public static int SurrenderEvents;
        public static int EscortEvents;
        public static int WoundedTreatedCount;
        public static int RescueDragCount;
        public static int PenetrationHits;
        public static int RicochetHits;
        public static int CaptureFlips;
        public static int PowExecutionsWitnessed;
        public static int NeckWoundEvents;
        public static int FemoralWoundEvents;
        public static int WoundAnimEvents;
        public static int HitReactionEvents;
        public static int OpenFieldBandagesBlocked;
        public static int FakeSurrendersPlanned;
        public static int FakeSurrenderAmbushes;
        public static int WeaponsDropped;
        public static int WeaponsPickedUp;
        public static int AiWeaponPickupLoopsBlocked;
        public static int CiviliansSpawned;
        public static int CivilianEvacEvents;
        public static int MapSmokeCulled;
        public static int MapObjectsCulled;
        public static int UprightCorpsesNudged;
        public static int EarlyGrenadesBlocked;
        public static int GrenadesApproved;
        public static int CommanderRallies;
        public static int OrganHitsRecorded;
        public static int SpinalParalysisEvents;
        public static int BodyDeformationsApplied;
        public static int ThroughPerforationsCreated;
        public static int BoneFracturesRecorded;
        public static int KneeShatterCollapses;
        public static int DefensiveHandShieldEvents;
        public static int SquadIntelCalloutsShared;
        public static int SquadIntelForgottenEvents;
        public static int VoiceLinesPlayed;
        public static int VoiceLinesThrottled;
        public static int EnhancedTracersFired;
        public static int MaterialImpactsRendered;
        public static int PrisonersLiberated;
        public static int FriendlyDesertersShot;
        public static int LimbsDismembered;
        public static int DeathPhysicsApplied;
        public static int CollateralHitsRecorded;
        public static int BoneDeflectionsRecorded;
        public static int VesselHitsRecorded;
        public static int WallBloodDecalsSpawned;

        public static int AutopilotShotsFired;
        public static int AutopilotGrenadesThrown;
        public static int AutopilotSelfHeals;
        public static int AutopilotDronesEngaged;
        public static int AutopilotStuckRecoveries;
        public static int AutopilotJamsCleared;

        // Utility AI intent distribution & switching telemetry + POW v2 + frame spike attribution
        public static readonly int[] UtilityIntentCounts = new int[8];
        public static int UtilityIntentEvaluations;
        public static int UtilityIntentSwitches;
        /// <summary>Decisions taken with no known enemy: "Hold" there means "follow the normal advance", not "stand still".</summary>
        public static int UtilityNoContactEvaluations;
        public static float PanicSeconds;
        public static int PanicGoalFlips;
        public static int PowInterrogationsCompleted;
        public static int PowHandsBoundCount;
        public static int FrameVoiceDecodes;

        public static int TotalStuckEvents;
        public static int RecoveredStuckCount;
        public static readonly HashSet<int> UniqueStuckNpcIds = new HashSet<int>();

        public static int OrdersIssued;
        public static int OrdersCompleted;

        public static int PathCount;
        public static double TotalPathMs;
        public static double MaxPathMs;

        private static readonly object pathSync = new object();

        public static event Action<int, string> OnNpcStuckProblem;

        public static void Reset()
        {
            SuppressionPinEvents = 0;
            MoralePanicEvents = 0;
            SurrenderEvents = 0;
            EscortEvents = 0;
            WoundedTreatedCount = 0;
            RescueDragCount = 0;
            PenetrationHits = 0;
            RicochetHits = 0;
            CaptureFlips = 0;
            PowExecutionsWitnessed = 0;
            NeckWoundEvents = 0;
            FemoralWoundEvents = 0;
            WoundAnimEvents = 0;
            HitReactionEvents = 0;
            OpenFieldBandagesBlocked = 0;
            FakeSurrendersPlanned = 0;
            FakeSurrenderAmbushes = 0;
            WeaponsDropped = 0;
            WeaponsPickedUp = 0;
            AiWeaponPickupLoopsBlocked = 0;
            CiviliansSpawned = 0;
            CivilianEvacEvents = 0;
            MapSmokeCulled = 0;
            MapObjectsCulled = 0;
            UprightCorpsesNudged = 0;
            EarlyGrenadesBlocked = 0;
            GrenadesApproved = 0;
            CommanderRallies = 0;
            OrganHitsRecorded = 0;
            SpinalParalysisEvents = 0;
            BodyDeformationsApplied = 0;
            ThroughPerforationsCreated = 0;
            BoneFracturesRecorded = 0;
            KneeShatterCollapses = 0;
            DefensiveHandShieldEvents = 0;
            SquadIntelCalloutsShared = 0;
            SquadIntelForgottenEvents = 0;
            VoiceLinesPlayed = 0;
            VoiceLinesThrottled = 0;
            EnhancedTracersFired = 0;
            MaterialImpactsRendered = 0;
            PrisonersLiberated = 0;
            FriendlyDesertersShot = 0;
            LimbsDismembered = 0;
            DeathPhysicsApplied = 0;
            CollateralHitsRecorded = 0;
            BoneDeflectionsRecorded = 0;
            VesselHitsRecorded = 0;
            WallBloodDecalsSpawned = 0;

            AutopilotShotsFired = 0;
            AutopilotGrenadesThrown = 0;
            AutopilotSelfHeals = 0;
            AutopilotDronesEngaged = 0;
            AutopilotStuckRecoveries = 0;
            AutopilotJamsCleared = 0;

            Array.Clear(UtilityIntentCounts, 0, UtilityIntentCounts.Length);
            UtilityIntentEvaluations = 0;
            UtilityIntentSwitches = 0;
            UtilityNoContactEvaluations = 0;
            PanicSeconds = 0f;
            PanicGoalFlips = 0;
            PowInterrogationsCompleted = 0;
            PowHandsBoundCount = 0;
            FrameVoiceDecodes = 0;

            TotalStuckEvents = 0;
            RecoveredStuckCount = 0;
            lock (UniqueStuckNpcIds)
            {
                UniqueStuckNpcIds.Clear();
            }

            OrdersIssued = 0;
            OrdersCompleted = 0;

            lock (pathSync)
            {
                PathCount = 0;
                TotalPathMs = 0.0;
                MaxPathMs = 0.0;
            }
        }

        public static void RecordPath(double ms)
        {
            if (double.IsNaN(ms) || double.IsInfinity(ms) || ms < 0.0) return;
            lock (pathSync)
            {
                PathCount++;
                TotalPathMs += ms;
                if (ms > MaxPathMs) MaxPathMs = ms;
            }
        }

        public static void RecordStuck(int npcId, string detail)
        {
            Interlocked.Increment(ref TotalStuckEvents);
            lock (UniqueStuckNpcIds)
            {
                UniqueStuckNpcIds.Add(npcId);
            }

            Action<int, string> handler = OnNpcStuckProblem;
            if (handler == null) return;
            Delegate[] list = handler.GetInvocationList();
            for (int i = 0; i < list.Length; i++)
            {
                try
                {
                    ((Action<int, string>)list[i]).Invoke(npcId, detail);
                }
                catch (Exception ex)
                {
                    ModDiagnostics.LogCaught("TacticalTelemetry.OnNpcStuckProblem", ex);
                }
            }
        }

        public static void NotifyFrameVoiceDecode(int clipsDecoded = 1)
        {
            if (clipsDecoded > 0)
                Interlocked.Add(ref FrameVoiceDecodes, clipsDecoded);
        }

        public static void RecordUtilityIntent(int intentIndex, bool switched)
        {
            if ((uint)intentIndex < 8u)
            {
                UtilityIntentCounts[intentIndex]++;
                UtilityIntentEvaluations++;
                if (switched) UtilityIntentSwitches++;
            }
        }

        public static double AvgPathMs
        {
            get
            {
                lock (pathSync)
                {
                    return PathCount > 0 ? TotalPathMs / PathCount : 0.0;
                }
            }
        }
    }
}
