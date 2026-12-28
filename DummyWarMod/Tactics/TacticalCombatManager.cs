using System;
using System.Collections.Generic;
using System.Reflection;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Audio;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using DummyWarMod.Weapons;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace DummyWarMod.Tactics
{
    /// <summary>
    /// Per-soldier runtime tactical state bridged to Pure Simulation models.
    /// </summary>
    public sealed class SoldierTacticalState
    {
        public int InstanceId;
        public int Team;
        public int SquadSlot;
        public FireteamRole Role;
        public SuppressionModel Suppression = new SuppressionModel();
        public MoraleModel Morale = new MoraleModel(85f, 0.65f);
        public MedicalModel Medical = new MedicalModel();
        public BotTraits Traits;
        public SoldierSkillProfile Skills;
        public IntentCommitmentState IntentCommitment;
        public WitnessMemory Memory = new WitnessMemory();
        public FireteamRole PendingRole;
        public float PendingRoleApplyAt = -100f;
        public BoundingOverwatchPhase BoundingPhase = BoundingOverwatchPhase.FreeMove;
        public int LastSpottedEnemyId;
        public float ReactionReadyAt = -100f;
        public bool WasReloading;
        public bool WasMagEmpty;
        public bool WasLowAmmo;
        public bool WasWeaponJammed;
        public float LastRoomClearCallAt = -100f;
        public NeckWoundModel NeckWound = new NeckWoundModel();
        public WoundAnimationModel WoundAnim = new WoundAnimationModel();
        public AnatomyModel Anatomy = new AnatomyModel();
        public PoseArbiterModel PoseArbiter = new PoseArbiterModel();
        public SquadIntelModel SquadIntel = new SquadIntelModel();
        public SoldierBeliefModel Belief = new SoldierBeliefModel();

        public SuppressionSnapshot LastSuppression;
        public MoraleSnapshot LastMorale;
        public MedicalSnapshot LastMedical;
        public SituationalDecision LastDecision = new SituationalDecision { Intent = TacticalIntent.HoldAndEngage, SpeedMult = 1.0f };
        public NeckWoundSnapshot LastNeck;
        public WoundAnimSnapshot LastWoundAnim;
        public AnatomySnapshot LastAnatomy;
        public PoseArbiterOutput LastPose;
        public SquadContactReport LastSquadReport;
        public BeliefSnapshot LastBelief;
        public bool WasInCloseQuarters;
        public BotEmotion CurrentEmotion = BotEmotion.Calm;
        public float NextWoundVoiceAt;

        public HitZone BoneFractureZone;
        public Vector3 BoneFractureLocalPoint;
        public Vector3 ThreatAimSourceWorld;
        public bool EnemyApproachingClose;
        public bool EnemyAimingAtMe;
        public float NearestThreatDist = 999f;
        public bool WasDefensiveShielding;

        // Individual hit reaction state (prevents dumb open-field bandaging!)
        public HitReactionKind ActiveHitReaction = HitReactionKind.None;
        public float HitReactionUntil = -100f;
        public Vector3 HitReactionGoal;
        public bool HasHitReactionGoal;

        // Realistic ballistic plate durability (front=0, back=1) + helmet shell degradation & post-armor residual energy (BP-005)
        public readonly int[] PlateDamage = new int[2];
        public int HelmetDamage;
        public float PendingArmorResidualEnergy = -1f;

        // Neck & generalized wound local attachment points
        public Vector3 NeckLocalPoint = new Vector3(0f, 0.21f, 0.055f);
        public Vector3 NeckLocalNormal = Vector3.forward;
        public float NeckNextSprayAt;
        public float NeckNextDripAt;

        public HitZone WoundTargetZone;
        public Vector3 WoundLocalPoint;
        public Vector3 WoundLocalNormal = Vector3.forward;
        public float WoundNextSprayAt;
        public float WoundNextDripAt;

        public PrisonerCommand PowCommand = PrisonerCommand.None;
        public PerfidyState Perfidy = PerfidyState.None;
        public SurrenderPhase SurrenderStage = SurrenderPhase.None;
        public float HesitationStartedAt = -100f;
        public CombatBrain HesitationConfronter;
        public int DirectDemandCount;
        public float LastDirectDemandAt = -100f;
        public float NextPowPleadVoiceAt;
        public float PendingSurrenderVoiceDelaySec;
        public float SurrenderGraceUntil = -100f;
        public float LastCombatShotBeforeSurrenderAt = -100f;
        public PrisonerPosturePlan LastPowPosture;
        public float FakeSurrenderStartedAt = -100f;
        public float SurrenderedAt = -100f;
        public float LiberatedAt = -100f;
        public CarriedRifle AmbushScrambleWeapon;
        public float AmbushScrambleWeaponSetAt = -100f;
        public float NextPickupLoopTelemetryAt = -100f;
        public CombatBrain PlayerCaptor;
        public CombatBrain OriginalCaptor;
        public bool CaptorWasAlive;
        public float CaptorNeutralizedAt = -100f;
        public Vector3 PowHoldPosition;
        public float UnguardedSeconds;
        public bool WasCaptiveBeforeDeath;
        public bool CompletelyDisarmed;
        public bool HandsBound;
        public bool Interrogated;
        public bool TreatedByCaptor;
        public SurrenderFeedbackKind LastSurrenderFeedback = SurrenderFeedbackKind.None;
        public float SurrenderFeedbackUntil = -100f;

        // Friendly deserter / commissar response state
        public CombatBrain DeserterExecutionTarget;
        public float DeserterExecUntil = -100f;
        public bool TargetedByFriendlyCommissar;
        public bool FriendlyDeserterShotRecorded;
        public float CommissarDeterrenceUntil = -100f;
        public bool IsCommissarDeterred => Time.time < CommissarDeterrenceUntil;

        // Controlled tactical withdrawal goal (replaces blind vanilla panic!)
        public Vector3 WithdrawGoal;
        public bool HasWithdrawGoal;
        public float WithdrawGoalUntil = -100f;

        // Panic: one place to run to, kept until he gets there or the time is up
        public Vector3 PanicGoal;
        public float PanicGoalUntil = -100f;
        // Last step in panic and where he was running
        public float LastPanicAt = -100f;
        public Vector3 LastPanicDest;
        public float NextVengeanceSpreadAt;
        public float LastSituationalGrenadeAt = -100f;
        public float GrenadeInitialHoldSec = 20f;
        public float CommanderRallyUntil = -100f;
        public float NextCommanderRallyAt = 6f;
        public int VoiceProfileId;
        public bool IsRallySteeled => Time.time < CommanderRallyUntil;

        // Flanking & movement state
        public Vector3 FlankWaypoint;
        public bool HasFlankWaypoint;
        public float FlankWaypointSetAt = -100f;

        // Player tactical squad order (IDEA-001: U -> 1..5)
        public PlayerSquadOrderKind ActivePlayerOrderKind = PlayerSquadOrderKind.FreeRoam;
        public Vector3 PlayerOrderGoal;
        public Vector3 PlayerOrderAimPoint;
        public float PlayerOrderExpiresAt = -100f;
        public bool HasActivePlayerOrder => ActivePlayerOrderKind != PlayerSquadOrderKind.FreeRoam && Time.time < PlayerOrderExpiresAt;

        // Low-light muzzle flash unmasking timer (IDEA-002G: zero-GC lookup in CanSee/AimWithError)
        public float MuzzleFlashUntil = -100f;

        // Flashbang ("Zarya-2", IDEA-011) temporary blindness & aim penalty + AI ammo scavenge throttle (IDEA-008)
        public float BlindedUntil = -100f;
        public float BlindAimPenaltyDeg;
        public bool BlindShieldEyes;
        public float NextAmmoScavengeAt;

        // What this man has seen of the ground, and his own way of moving and fighting
        public BotTerrainNavigator Nav;
        public BotStyleRuntime StyleRuntime;

        // Anti-stuck tracker
        public Vector3 LastProgressPos;
        public float StuckTimer;
        public int StuckEscalation;
        public bool CurrentlyStuck;
        public float LastStuckCountedAt = -100f;
        public Vector3 ActiveDetourTarget;
        public float DetourUntil = -100f;
        public float NextPassAt = -100f;
        public float AvoidCommitSide;
        public float AvoidCommitUntil = -100f;
        // Test lab trace of the time spent on one spot
        public int DbgTurns, DbgGoals, DbgTicks;
        public float DbgPath, DbgStart;
        public Vector3 DbgDir, DbgGoal, DbgPos;

        // Order tracking for telemetry
        public Vector3 TrackedOrderGoal;
        public bool HasTrackedOrder;

        // Anti-spam cooldown for open-field bandaging check + cached visual look + stuck slung/stowed weapon recovery
        public float NextOpenFieldAidBlockUntil;
        public float WeaponRecoverTimer;
        public SoldierLook CachedLook;

        // Lifecycle tracking
        public bool WasAlive = true;
        public bool WasPanicked;
        public bool WasPinned;
        public float LastSeverity;
        public float NextSurrenderCheck;

        // Physics/AI LOD cached assignment
        public LodAssignment Lod = new LodAssignment
        {
            Tier = PhysicsLodTier.NearFull,
            SolverIterations = 24,
            SolverVelocityIterations = 6,
            EnableInterpolation = true,
            SleepThreshold = 0.005f,
            AiTickDivisor = 1
        };
        public PhysicsLodTier AppliedLodTier = (PhysicsLodTier)(-1);
        public bool AppliedWoundDecalsDisabled;
    }

    /// <summary>
    /// Coordinates all realistic combat subsystems (Suppression, Morale, Medical/CASEVAC,
    /// Prisoners/Escort, Fireteam Flanking, Anti-Stuck, SpatialGrid O(1) queries).
    /// </summary>
    public sealed partial class TacticalCombatManager : MonoBehaviour
    {
        public static TacticalCombatManager Instance { get; private set; }
        public static int ActiveBrokenArmCount { get; private set; }

        public readonly SpatialGrid<CombatBrain> SoldierGrid = new SpatialGrid<CombatBrain>(14f);
        public readonly SpatialGrid<CoverPoint> CoverGrid = new SpatialGrid<CoverPoint>(16f);
        public static readonly WeaponPickupArbiterModel AiPickupArbiter = new WeaponPickupArbiterModel();

        public static void NotifyAiWeaponPickup(CombatBrain actor, CarriedRifle picked, CarriedRifle dropped)
        {
            if (actor == null || actor.PlayerControlled) return;
            AiPickupArbiter.RecordBotPickedUpWeapon(
                actor.GetInstanceID(),
                picked != null ? picked.GetInstanceID() : 0,
                dropped != null ? dropped.GetInstanceID() : 0,
                Time.time);
        }

        public static void NotifyAiWeaponDropped(CombatBrain actor, CarriedRifle dropped)
        {
            if (actor == null || actor.PlayerControlled || dropped == null) return;
            AiPickupArbiter.RecordBotDroppedWeapon(actor.GetInstanceID(), dropped.GetInstanceID(), Time.time);
        }

        private static bool HasOwnUsableWeapon(CombatBrain b)
        {
            if (b == null || b.Body == null) return false;
            ArenaTarget body = b.Body;
            return IsOwnUsableSlotWeapon(b.Primary, body)
                || IsOwnUsableSlotWeapon(b.Shotgun, body)
                || IsOwnUsableSlotWeapon(b.Sidearm, body);
        }

        private static bool IsOwnUsableSlotWeapon(CarriedRifle w, ArenaTarget body)
        {
            if (w == null || w.Owner != body || !w.gameObject.activeInHierarchy) return false;
            if (!w.Stowed && !w.Slung && !w.Held) return false;
            return w.Loaded > 0 || (w.Spare != null && w.Spare.Count > 0);
        }

        private static AiPickupEligibilityInput BuildAiPickupEligibility(CombatBrain b, SoldierTacticalState st)
        {
            ArenaTarget body = b != null ? b.Body : null;
            bool dead = body == null || (body.Body != null && body.Body.Dead);
            return new AiPickupEligibilityInput
            {
                IsAlive = b != null && b.Alive && !dead,
                IsPlayerControlled = b != null && b.PlayerControlled,
                IsArmed = body != null && body.Armed,
                IsWalking = body != null && body.Phase == ActiveRagdollPhase.Walking,
                CanHoldRifle = body != null && body.CanHoldRifle,
                InVehicle = body != null && body.Vehicle != null,
                IsCaptive = b != null && b.Captive != CombatBrain.Captivity.None,
                IsThrowing = body != null && body.Throwing,
                IsPickingUp = body != null && body.PickingUp,
                IsHoldingWound = body != null && body.HoldingWound,
                IsAiding = b != null && b.Aiding,
                IsTreating = b != null && b.Treating,
                IsPiloting = b != null && b.Piloting,
                HasDraggingOrPatient = b != null && (b.Dragging != null || b.Patient != null),
                HasDroneOrBomber = b != null && (b.Bomber != null || b.Drone != null),
                HasBlockingWoundOrArmInjury = st != null && (
                    st.NeckWound.Active
                    || st.WoundAnim.ActiveKind == WoundAnimKind.FemoralLegArtery
                    || st.Anatomy.ArmsParalyzed
                    || st.Anatomy.RightArmBroken),
                PoseBlocksWeapon = st != null && st.LastPose.WinningState >= ExclusivePoseState.SelfAidBandaging,
                HasOwnUsableStowedOrSlungWeapon = HasOwnUsableWeapon(b)
            };
        }

        private readonly Dictionary<int, SoldierTacticalState> states = new Dictionary<int, SoldierTacticalState>(256);
        private readonly List<int> pruneIds = new List<int>(64);
        private readonly List<CombatBrain> queryScratch = new List<CombatBrain>(64);
        private readonly List<CombatBrain> helperQueryScratch = new List<CombatBrain>(64);
        private readonly List<CombatBrain> deserterScanScratch = new List<CombatBrain>(32);
        private readonly List<CoverPoint> coverScratch = new List<CoverPoint>(16);
        private readonly HashSet<int> aliveIdsScratch = new HashSet<int>();
        private readonly Vector3[] teamCmdPosScratch = new Vector3[2];
        private readonly bool[] teamHasCmdScratch = new bool[2];
        private readonly float[] teamSumMoraleScratch = new float[2];
        private readonly int[] teamCntMoraleScratch = new int[2];
        private readonly List<CombatBrain> teamList0 = new List<CombatBrain>(128);
        private readonly List<CombatBrain> teamList1 = new List<CombatBrain>(128);
        private readonly List<SquadOrderCandidate> squadOrderCandidatesScratch = new List<SquadOrderCandidate>(32);
        private readonly List<SquadOrderAssignment> squadOrderResultsScratch = new List<SquadOrderAssignment>(6);
        private readonly List<CombatBrain> squadOrderBrainsScratch = new List<CombatBrain>(32);
        public readonly SquadPlanState[] TeamPlans = new SquadPlanState[2];
        private readonly int[] teamInitialCount = new int[2];
        private readonly List<SquadMemberBrief> squadBriefScratch = new List<SquadMemberBrief>(64);
        private readonly List<FireteamRole> squadRoleScratch = new List<FireteamRole>(64);
        private static readonly MethodInfo MiBrainTacticalReload = AccessTools.Method(typeof(CombatBrain), "TacticalReload");

        public readonly List<KillzoneEntry>[] Killzones = new List<KillzoneEntry>[2]
        {
            new List<KillzoneEntry>(32),
            new List<KillzoneEntry>(32)
        };

        public readonly float[] TeamAverageMorale = new float[2] { 85f, 85f };
        public readonly int[] TeamPanickedCount = new int[2];
        public readonly int[] TeamSurrenderedCount = new int[2];

        // Interactive Y Prisoner Command HUD state
        public CombatBrain ActivePowMenuTarget { get; private set; }
        public float PowMenuExpiresAt { get; private set; }
        public bool IsPowMenuOpen => ActivePowMenuTarget != null && ActivePowMenuTarget.Alive && Time.unscaledTime < PowMenuExpiresAt;

        // Interactive U Player Squad Command HUD state (IDEA-001)
        public float SquadMenuExpiresAt { get; private set; }
        public bool IsSquadMenuOpen => ModConfig.EnablePlayerSquadCommands.Value && Time.unscaledTime < SquadMenuExpiresAt;
        public PlayerSquadOrder ActivePlayerSquadOrder { get; private set; }
        public int ActivePlayerOrderUnitCount { get; private set; }

        private readonly float[] lastTeamGrenadeAt = new float[2] { -100f, -100f };
        private readonly float[] lastTeamDeserterExecAt = new float[2] { -100f, -100f };
        private struct GrenadeZoneRecord { public int Team; public Vector3 Target; public float Time; }
        private readonly List<GrenadeZoneRecord> recentGrenadeZones = new List<GrenadeZoneRecord>(16);

        private struct ActiveGrenadeAlert
        {
            public HandGrenade Grenade;
            public Rigidbody Rb;
            public CombatBrain Thrower;
            public int ThrowerTeam;
            public float ThrownAt;
            public bool WarnedEnemyTeam;
            public bool WarnedFriendlyTeam;
        }
        private readonly List<ActiveGrenadeAlert> activeGrenadeAlerts = new List<ActiveGrenadeAlert>(16);
        private readonly List<CombatBrain> grenadeAlertScratch = new List<CombatBrain>(24);
        public float BattleStartedAt { get; private set; }
        public float MatchElapsedSeconds => Mathf.Max(0f, Time.time - BattleStartedAt);
        private bool wasEditingLastFrame;

        private float nextGridRebuild;
        private float nextTacticalStep;
        private float nextCoordStep;
        private int lastCoverCount = -1;
        private int tacticalStepParity;
        private int coordStepParity;

        public static SimVec3 ToSim(Vector3 v) => new SimVec3(v.x, v.y, v.z);
        public static Vector3 ToUnity(SimVec3 v) => new Vector3(v.X, v.Y, v.Z);

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (Instance == this) Instance = null;
        }

        private void OnSceneLoaded(Scene s, LoadSceneMode m)
        {
            ResetAll();
        }

        public void ResetAll()
        {
            states.Clear();
            SoldierGrid.Clear();
            CoverGrid.Clear();
            Killzones[0].Clear();
            Killzones[1].Clear();
            TeamAverageMorale[0] = TeamAverageMorale[1] = 85f;
            TeamPanickedCount[0] = TeamPanickedCount[1] = 0;
            TeamSurrenderedCount[0] = TeamSurrenderedCount[1] = 0;
            TeamPlans[0].Reset();
            TeamPlans[1].Reset();
            teamInitialCount[0] = teamInitialCount[1] = 0;
            lastTeamGrenadeAt[0] = lastTeamGrenadeAt[1] = -100f;
            lastTeamDeserterExecAt[0] = lastTeamDeserterExecAt[1] = -100f;
            recentGrenadeZones.Clear();
            activeGrenadeAlerts.Clear();
            BattleStartedAt = Time.time;
            lastCoverCount = -1;
            nextGridRebuild = 0f;
            nextTacticalStep = 0f;
            nextCoordStep = 0f;
            ActiveBrokenArmCount = 0;
            TacticalPatches.ResetObstacleMaterialCache();
            BallisticsVfxPatches.ResetCache();
            SoldierRoleVisuals.ClearCaches();
            ClearGrenadeBackoffCache();
            AiPickupArbiter.Reset();
            ClosePowMenu();
            CloseSquadMenu();
            ActivePlayerSquadOrder = default;
            ActivePlayerOrderUnitCount = 0;
        }

        public SoldierTacticalState GetState(CombatBrain brain)
        {
            if (brain == null) return null;
            int id = brain.GetInstanceID();
            if (!states.TryGetValue(id, out SoldierTacticalState st))
            {
                BotTraits traits = BotPersonalityModel.GenerateTraits(
                    id ^ (brain.Team * 7919),
                    brain.Duty == CombatBrain.Role.Commander,
                    brain.Duty == CombatBrain.Role.Medic);
                SoldierSkillProfile skills = BotPersonalityModel.GenerateSkillProfile(id ^ (brain.Team * 7919), in traits);
                float bravery = Mathf.Clamp(brain.Bravery + (traits.Aggression - traits.SelfPreservation) * 0.16f, 0.30f, 0.95f);
                st = new SoldierTacticalState
                {
                    InstanceId = id,
                    Team = Mathf.Clamp(brain.Team, 0, 1),
                    Traits = traits,
                    Skills = skills,
                    Morale = new MoraleModel(85f, bravery),
                    LastProgressPos = SafePos(brain),
                    WasAlive = brain.Alive,
                    GrenadeInitialHoldSec = GrenadeDisciplineModel.ComputeInitialHoldSeconds(id ^ (brain.Team * 131), traits.Archetype),
                    VoiceProfileId = (Mathf.Abs(id) % 6),
                    Nav = new BotTerrainNavigator(id ^ (brain.Team * 7919), traits.Caution),
                    StyleRuntime = new BotStyleRuntime(id ^ (brain.Team * 7919), in traits)
                };
                states[id] = st;
                Missions.SquadCampaignSystem.Instance?.ApplyTo(brain, st);
                SoldierRoleVisuals.EnsureRoleMarkers(brain, st.Team, brain.Duty);
            }
            return st;
        }

        /// <summary>Where the bot believes his enemy is: the real place only while he sees him, otherwise the last one he knew.</summary>
        public static Vector3 PerceivedEnemyPos(CombatBrain b)
        {
            if (b.EnemyVisible || TacticalReflectionCache.BrainEnemyLastSeenRef == null) return SafePos(b.Enemy);
            if (TacticalReflectionCache.BrainEnemySeenAtRef != null
                && Time.time - TacticalReflectionCache.BrainEnemySeenAtRef(b) < 0.8f) return SafePos(b.Enemy);
            Vector3 last = TacticalReflectionCache.BrainEnemyLastSeenRef(b);
            return last.sqrMagnitude > 0.01f ? last : SafePos(b.Enemy);
        }

        /// <summary>An enemy counts only when he gave himself away: he is the one being fought, he fired, or he is within earshot of steps.</summary>
        private static bool IsAwareOf(CombatBrain b, CombatBrain other, float sqrDistance)
        {
            if (sqrDistance < 4.5f * 4.5f) return true;
            if (Time.time - other.LastShotTime < 12f) return true; // a shot close by is not forgotten in a moment
            return other == b.Enemy && (b.EnemyVisible || (TacticalReflectionCache.BrainEnemySeenAtRef != null
                && Time.time - TacticalReflectionCache.BrainEnemySeenAtRef(b) < 20f));
        }

        private static float FlatDist(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        public static Vector3 SafePos(CombatBrain b)
        {
            if (b == null) return Vector3.zero;
            if (b.Body != null && b.Body.Body != null && b.Body.Body.Pelvis != null && b.Body.Body.Pelvis.Body != null)
                return b.Body.Body.Pelvis.Body.position;
            return b.transform.position;
        }

        public static void GetObserverEyeAndForward(CombatBrain b, out Vector3 eyePos, out Vector3 forward)
        {
            if (b != null && b.PlayerControlled)
            {
                BattleDirector dir = BattleDirector.Instance;
                Camera cam = (dir != null && dir.View != null) ? dir.View : ModCameraUtil.GetActiveCamera();
                if (cam != null)
                {
                    eyePos = cam.transform.position;
                    forward = cam.transform.forward;
                    if (forward.sqrMagnitude > 1e-4f) { forward.Normalize(); return; }
                }
            }

            if (b != null && b.Body != null && b.Body.Body != null && b.Body.Body.Head != null)
            {
                HitZone head = b.Body.Body.Head;
                eyePos = head.Body != null ? head.Body.position : head.transform.position;
                Vector3 hf = head.transform.forward;
                if (b.Body.Body.Chest != null)
                {
                    Vector3 cf = b.Body.Body.Chest.transform.forward;
                    Vector3 blended = hf * 0.65f + cf * 0.35f;
                    if (blended.sqrMagnitude > 1e-4f) { forward = blended.normalized; return; }
                }
                if (hf.sqrMagnitude > 1e-4f) { forward = hf.normalized; return; }
            }

            eyePos = SafePos(b) + Vector3.up * 1.45f;
            forward = (b != null && b.transform.forward.sqrMagnitude > 1e-4f) ? b.transform.forward.normalized : Vector3.forward;
        }

        public static bool IsSoldierConscious(CombatBrain b, float minConsciousness = 0.28f)
        {
            if (b == null || !b.Alive) return false;
            if (b.Body != null && b.Body.Body != null && b.Body.Body.Dead) return false;
            if (b.Body != null && b.Body.Vitals != null && b.Body.Vitals.Consciousness < minConsciousness) return false;
            return true;
        }

        public bool IsSoldierBlinded(CombatBrain b)
        {
            if (b == null) return false;
            return states.TryGetValue(b.GetInstanceID(), out SoldierTacticalState st) && Time.time < st.BlindedUntil;
        }

        public static int GetLimbSide(RagdollBody rag, HitZone zone)
        {
            if (rag == null || zone == null) return -1;
            if ((rag.Thighs != null && rag.Thighs.Length >= 2 && zone == rag.Thighs[0])
                || (rag.Shins != null && rag.Shins.Length >= 2 && zone == rag.Shins[0])
                || (rag.Feet != null && rag.Feet.Length >= 2 && zone == rag.Feet[0])
                || (rag.UpperArms != null && rag.UpperArms.Length >= 2 && zone == rag.UpperArms[0])
                || (rag.Forearms != null && rag.Forearms.Length >= 2 && zone == rag.Forearms[0])
                || (rag.Hands != null && rag.Hands.Length >= 2 && zone == rag.Hands[0]))
                return 0;
            if ((rag.Thighs != null && rag.Thighs.Length >= 2 && zone == rag.Thighs[1])
                || (rag.Shins != null && rag.Shins.Length >= 2 && zone == rag.Shins[1])
                || (rag.Feet != null && rag.Feet.Length >= 2 && zone == rag.Feet[1])
                || (rag.UpperArms != null && rag.UpperArms.Length >= 2 && zone == rag.UpperArms[1])
                || (rag.Forearms != null && rag.Forearms.Length >= 2 && zone == rag.Forearms[1])
                || (rag.Hands != null && rag.Hands.Length >= 2 && zone == rag.Hands[1]))
                return 1;
            return -1;
        }

        public static void SetVanillaSuppression(CombatBrain brain, float val)
        {
            if (brain == null || TacticalReflectionCache.BrainSetSuppression == null) return;
            try
            {
                TacticalReflectionCache.BrainSetSuppression(brain, Mathf.Clamp01(val));
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("TacticalMgr.SetSuppression", ex);
            }
        }

        public static void SetVanillaPanicUntil(CombatBrain brain, float until)
        {
            if (brain == null || TacticalReflectionCache.BrainPanicUntilRef == null) return;
            try
            {
                ref float cur = ref TacticalReflectionCache.BrainPanicUntilRef(brain);
                if (until > cur) cur = until;
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("TacticalMgr.SetPanicUntil", ex);
            }
        }

        public static CoverPoint GetVanillaCover(CombatBrain brain)
        {
            return (brain != null && TacticalReflectionCache.BrainCoverRef != null) ? TacticalReflectionCache.BrainCoverRef(brain) : null;
        }

        public static void ClearDestination(CombatBrain brain)
        {
            if (brain != null && TacticalReflectionCache.BrainHasDestRef != null)
                TacticalReflectionCache.BrainHasDestRef(brain) = false;
        }

        public static void ReleaseCover(CombatBrain brain)
        {
            if (brain != null && TacticalReflectionCache.BrainRelease != null)
            {
                try { TacticalReflectionCache.BrainRelease(brain); }
                catch (Exception ex) { ModDiagnostics.LogCaught("TacticalMgr.ReleaseCover", ex); }
            }
        }

        private void Update()
        {
            if (GameMenu.Blocking) return;

            bool editing = SandboxEditor.Editing;
            if (wasEditingLastFrame && !editing)
            {
                // Fresh battle start from Sandbox Editor -> reset opening grenade/surrender hold clock!
                BattleStartedAt = Time.time;
                lastTeamGrenadeAt[0] = lastTeamGrenadeAt[1] = -100f;
                lastTeamDeserterExecAt[0] = lastTeamDeserterExecAt[1] = -100f;
                recentGrenadeZones.Clear();
                activeGrenadeAlerts.Clear();
                TeamPlans[0].Reset();
                TeamPlans[1].Reset();
                teamInitialCount[0] = teamInitialCount[1] = 0;
            }
            wasEditingLastFrame = editing;

            HandlePlayerPrisonerInput();
            HandlePlayerSquadCommandInput();

            float now = Time.time;
            if (now >= nextGridRebuild)
            {
                nextGridRebuild = now + 0.14f;
                RebuildSpatialGrids();
            }

            if (now >= nextTacticalStep)
            {
                float dt = Mathf.Clamp(now - (nextTacticalStep - 0.25f), 0.05f, 0.5f);
                nextTacticalStep = now + 0.25f;
                StepTacticalStates(dt);
            }

            if (now >= nextCoordStep)
            {
                nextCoordStep = now + 1.2f;
                StepSquadCoordination();
            }
        }

        private void FixedUpdate()
        {
            if (GameMenu.Blocking) return;
            StepAllWoundsAndPosesFixed(Time.fixedDeltaTime);
        }

        public void RebuildSpatialGrids()
        {
            SoldierGrid.Clear();
            var all = CombatBrain.All;
            for (int i = 0; i < all.Count; i++)
            {
                CombatBrain b = all[i];
                if (b == null || b.Body == null || b.Body.Body == null) continue;
                Vector3 p = SafePos(b);
                SoldierGrid.Insert(b, p.x, p.z);
            }

            int coverCount = CoverPoint.All.Count;
            if (coverCount != lastCoverCount)
            {
                lastCoverCount = coverCount;
                CoverGrid.Clear();
                for (int i = 0; i < coverCount; i++)
                {
                    CoverPoint cp = CoverPoint.All[i];
                    if (cp == null) continue;
                    Vector3 p = cp.Position;
                    CoverGrid.Insert(cp, p.x, p.z);
                }
            }
        }

        private static readonly RaycastHit[] losScratch = new RaycastHit[6];

        public static bool HasClearThreatLineOfSight(Vector3 fromEye, Vector3 toChest)
        {
            Vector3 delta = toChest - fromEye;
            float dist = delta.magnitude;
            if (dist <= 0.75f) return true;
            Vector3 dir = delta / dist;
            int hits = Physics.RaycastNonAlloc(fromEye + dir * 0.35f, dir, losScratch, dist - 0.55f, -261, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hits; i++)
            {
                Collider col = losScratch[i].collider;
                if (col == null) continue;
                // Ignore held/dropped rifles, helmets, ragdoll limbs, and small loose physics props (< 95 kg)
                Rigidbody rb = col.attachedRigidbody;
                if (rb != null && !rb.isKinematic && rb.mass < 95f) continue;
                if (col.GetComponentInParent<CarriedRifle>() != null || col.GetComponentInParent<RagdollBody>() != null) continue;
                return false;
            }
            return true;
        }

        private void StepTacticalStates(float dt)
        {
            var all = CombatBrain.All;
            if (all.Count == 0)
            {
                if (states.Count > 0) states.Clear();
                if (activeGrenadeAlerts.Count > 0) activeGrenadeAlerts.Clear();
                return;
            }

            StepLiveGrenadeWarnings();

            // Compute active commanders per team
            Array.Clear(teamCmdPosScratch, 0, 2);
            Array.Clear(teamHasCmdScratch, 0, 2);
            Array.Clear(teamSumMoraleScratch, 0, 2);
            Array.Clear(teamCntMoraleScratch, 0, 2);
            Vector3[] cmdPos = teamCmdPosScratch;
            bool[] hasCmd = teamHasCmdScratch;
            float[] sumMorale = teamSumMoraleScratch;
            int[] cntMorale = teamCntMoraleScratch;
            TeamPanickedCount[0] = TeamPanickedCount[1] = 0;
            TeamSurrenderedCount[0] = TeamSurrenderedCount[1] = 0;
            TeamPlans[0].Reset();
            TeamPlans[1].Reset();
            teamInitialCount[0] = teamInitialCount[1] = 0;

            for (int i = 0; i < all.Count; i++)
            {
                CombatBrain b = all[i];
                if (b == null) continue;
                int t = Mathf.Clamp(b.Team, 0, 1);
                if (b.Alive && b.Captive == CombatBrain.Captivity.None && b.Duty == CombatBrain.Role.Commander)
                {
                    cmdPos[t] = SafePos(b);
                    hasCmd[t] = true;
                }
                if (b.Alive && b.Captive != CombatBrain.Captivity.None)
                {
                    TeamSurrenderedCount[t]++;
                }
            }

            bool supOn = ModConfig.EnableSuppressionOverhaul.Value;
            bool morOn = ModConfig.EnableMoraleSystem.Value;
            bool medOn = ModConfig.EnableMedicalOverhaul.Value;
            bool antiStuckOn = ModConfig.EnableAntiStuckAndNavFixes.Value;

            bool reverseStep = (tacticalStepParity++ & 1) != 0;
            int allCount = all.Count;
            for (int idx = 0; idx < allCount; idx++)
            {
                CombatBrain b = all[reverseStep ? (allCount - 1 - idx) : idx];
                if (b == null) continue;
                SoldierTacticalState st = GetState(b);
                int t = Mathf.Clamp(b.Team, 0, 1);
                st.Team = t;
                Vector3 pos = SafePos(b);

                // Detect death transition -> morale shock, friendly deserter / POW execution witness check, & killzone recording
                if (st.WasAlive && !b.Alive)
                {
                    st.WasAlive = false;
                    st.WeaponRecoverTimer = 0f;
                    if (b.Body != null && b.Body.Rifle != null && !b.Body.Rifle.Held && !b.Body.Rifle.Stowed)
                    {
                        WeaponDropPickupSystem.RegisterDropped(b.Body.Rifle);
                    }
                    RecordKillzone(t, pos, b.Duty == CombatBrain.Role.Commander ? 2.0f : 1.0f);

                    // Dynamic character evolution: credit confirmed kill to enemy attacker so rookies battle-harden!
                    if (b.Body != null && b.Body.LastAttacker != null && b.Body.LastAttacker.Brain != null)
                    {
                        CombatBrain killer = b.Body.LastAttacker.Brain;
                        if (killer != b && killer.Alive && killer.Team != b.Team)
                        {
                            SoldierTacticalState kst = GetState(killer);
                            if (kst != null) kst.Memory.RecordConfirmedKill();
                            if (!killer.PlayerControlled)
                            {
                                float kcDelay = VoicePerceptionModel.ComputeResponseDelaySec(0.45f, UnityEngine.Random.value);
                                VoiceSoundManager.Instance?.TryPlaySoldierVoice(killer, VoiceCategory.KillConfirm, kcDelay);
                            }
                        }
                    }

                    bool killedByFriendlyCommissar = st.TargetedByFriendlyCommissar
                        && b.Body != null && b.Body.LastAttacker != null
                        && b.Body.LastAttacker.Brain != null && b.Body.LastAttacker.Brain.Team == b.Team;

                    if (killedByFriendlyCommissar)
                    {
                        OnFriendlyDeserterShot(b, pos);
                    }
                    else if (PrisonerModel.CountsAsPowExecution(st.WasCaptiveBeforeDeath || b.Captive != CombatBrain.Captivity.None, st.Perfidy))
                    {
                        NotifyPowExecuted(b, pos);
                    }

                    if (morOn)
                    {
                        bool wasCmd = b.Duty == CombatBrain.Role.Commander;
                        SoldierGrid.QueryRadius(pos.x, pos.z, wasCmd ? 80f : 35f, helperQueryScratch);
                        bool allyDownCalled = false;
                        for (int k = 0; k < helperQueryScratch.Count; k++)
                        {
                            CombatBrain ally = helperQueryScratch[k];
                            if (ally != null && ally != b && ally.Alive && ally.Team == t)
                            {
                                float d = Vector3.Distance(pos, SafePos(ally));
                                SoldierTacticalState ast = GetState(ally);
                                ast.Morale.OnAllyKilledNearby(d, wasCmd);
                                ast.Memory.RecordAllyDeath();
                                if (!allyDownCalled && !ally.PlayerControlled && d <= 18f)
                                {
                                    allyDownCalled = true;
                                    float adDelay = VoicePerceptionModel.ComputeResponseDelaySec(0.55f, UnityEngine.Random.value);
                                    VoiceSoundManager.Instance?.TryPlaySoldierVoice(ally, VoiceCategory.AllyDownCall, adDelay);
                                }
                            }
                        }
                    }
                    continue;
                }

                if (!b.Alive) continue;
                st.WasCaptiveBeforeDeath = b.Captive != CombatBrain.Captivity.None && st.Perfidy != PerfidyState.AmbushTriggered;
                if (st.BlindShieldEyes && Time.time >= st.BlindedUntil)
                {
                    st.BlindShieldEyes = false;
                    st.BlindAimPenaltyDeg = 0f;
                }
                else if (st.BlindAimPenaltyDeg > 0f && Time.time >= st.BlindedUntil)
                {
                    st.BlindAimPenaltyDeg = 0f;
                }
                st.Memory.Step(dt);
                st.Anatomy.Step(dt);
                st.LastAnatomy = st.Anatomy.GetSnapshot();

                // Auto-recover own slung or unstow-orphaned rifle for healthy standing soldiers
                // (fixes vanilla ArenaTarget.regrab stalling on balance flicker / >=1.4m sling snag / EndRescue without Unstow)
                bool hasOwnStuckWeapon = RecoverStuckSlungOrStowedWeapon(b, st, dt);

                // Fake surrender / perfidy check + weapon scramble for ambushing bots
                if (b.Captive != CombatBrain.Captivity.None)
                {
                    StepPerfidyCheck(b, st, pos);
                }
                else if (st.AmbushScrambleWeapon != null)
                {
                    int botId = b.GetInstanceID();
                    int gunId = st.AmbushScrambleWeapon.GetInstanceID();
                    AiPickupEligibilityInput elig = BuildAiPickupEligibility(b, st);
                    bool expired = (Time.time - st.AmbushScrambleWeaponSetAt) > WeaponPickupArbiterModel.WeaponClaimDurationSec;
                    bool invalidTarget = st.AmbushScrambleWeapon.Held
                        || st.AmbushScrambleWeapon.Stowed
                        || WeaponDropPickupSystem.IsSlungOnLivingOwner(st.AmbushScrambleWeapon)
                        || !st.AmbushScrambleWeapon.gameObject.activeInHierarchy;

                    if (invalidTarget || expired || !AiPickupArbiter.CanBotScavengeFloorWeapon(elig, botId, Time.time) || !AiPickupArbiter.CanBotTargetWeapon(botId, gunId, Time.time))
                    {
                        AiPickupArbiter.ReleaseWeaponClaim(gunId);
                        st.AmbushScrambleWeapon = null;
                        if (Time.time >= st.NextPickupLoopTelemetryAt)
                        {
                            st.NextPickupLoopTelemetryAt = Time.time + 2.0f;
                            TacticalTelemetry.AiWeaponPickupLoopsBlocked++;
                        }
                    }
                    else if (Vector3.Distance(pos, st.AmbushScrambleWeapon.transform.position) < 2.2f)
                    {
                        WeaponDropPickupSystem.PickupWorldWeapon(b, st.AmbushScrambleWeapon);
                        st.AmbushScrambleWeapon = null;
                    }
                }
                else if (!hasOwnStuckWeapon && !b.PlayerControlled && b.Body != null && !b.Body.Armed)
                {
                    int botId = b.GetInstanceID();
                    AiPickupEligibilityInput elig = BuildAiPickupEligibility(b, st);
                    if (AiPickupArbiter.CanBotScavengeFloorWeapon(elig, botId, Time.time))
                    {
                        // Unarmed living bot with no usable stowed/slung gun grabs an unclaimed, non-ignored nearby weapon.
                        CarriedRifle nearGun = WeaponDropPickupSystem.FindNearestLooseWeaponForBot(pos, 4.5f, botId, AiPickupArbiter, Time.time);
                        if (nearGun != null)
                        {
                            int nearId = nearGun.GetInstanceID();
                            if (AiPickupArbiter.TryClaimWeapon(botId, nearId, Time.time))
                            {
                                if (Vector3.Distance(pos, nearGun.transform.position) < 1.9f)
                                {
                                    WeaponDropPickupSystem.PickupWorldWeapon(b, nearGun);
                                }
                                else
                                {
                                    st.AmbushScrambleWeapon = nearGun;
                                    st.AmbushScrambleWeaponSetAt = Time.time;
                                }
                            }
                        }
                    }
                    else if (Time.time >= st.NextPickupLoopTelemetryAt && WeaponDropPickupSystem.FindNearestLooseWeapon(pos, 2.5f, requireAmmo: false) != null)
                    {
                        st.NextPickupLoopTelemetryAt = Time.time + 2.5f;
                        TacticalTelemetry.AiWeaponPickupLoopsBlocked++;
                    }
                }
                else if (!b.PlayerControlled && b.Captive == CombatBrain.Captivity.None
                    && b.Body != null && b.Body.Armed && b.Body.Rifle != null && !b.Body.Rifle.Launcher
                    && Time.time >= st.NextAmmoScavengeAt)
                {
                    st.NextAmmoScavengeAt = Time.time + 2.5f;
                    WeaponDropPickupSystem.TryAiScavengeAmmo(b);
                }

                // Spread POW execution warning among nearby squadmates (< 15m) so unit stops trusting surrender
                if (st.Memory.WitnessedPowExecution && Time.time >= st.NextVengeanceSpreadAt)
                {
                    st.NextVengeanceSpreadAt = Time.time + 4.0f;
                    SoldierGrid.QueryRadius(pos.x, pos.z, 15f, helperQueryScratch);
                    for (int k = 0; k < helperQueryScratch.Count; k++)
                    {
                        CombatBrain mate = helperQueryScratch[k];
                        if (mate == null || mate == b || !mate.Alive || mate.Team != t || mate.PlayerControlled) continue;
                        SoldierTacticalState mst = GetState(mate);
                        if (!mst.Memory.WitnessedPowExecution)
                        {
                            mst.Memory.RecordPowExecutionWitnessed(directSight: false, Time.time);
                            TacticalTelemetry.PowExecutionsWitnessed++;
                        }
                    }
                }

                // Neighbor query via O(1) spatial grid + close aiming/approaching threat scan for wounded Defensive Hand-Shielding & POW liberation!
                SoldierGrid.QueryRadius(pos.x, pos.z, 34f, queryScratch);
                int nearbyAllies = 0;
                int nearbyEnemies = 0;
                int armedAllies24 = 0;
                int closeEnemies16 = 0;
                int enemies30 = 0;
                int activeGuards10WithLos = 0;
                float nearestEnemyDistAll = 999f;
                float nearestGuard18Dist = 18.01f;
                CombatBrain nearestGuard18 = null;
                bool isCaptiveNow = b.Captive != CombatBrain.Captivity.None;
                CombatBrain trackedCaptorForScan = isCaptiveNow
                    ? (st.PlayerCaptor != null ? st.PlayerCaptor : (b.Captor != null ? b.Captor : st.OriginalCaptor))
                    : null;
                float nearestThreat = 999f;
                bool enemyClose = false;
                bool enemyAiming = false;
                Vector3 threatAimSrc = pos + Vector3.forward * 4f;
                Vector3 myChestPos = (b.Body != null && b.Body.Body != null && b.Body.Body.Chest != null)
                    ? b.Body.Body.Chest.Body.position : (pos + Vector3.up * 0.9f);

                bool canCower = false;
                bool soldierBlindedNow = Time.time < st.BlindedUntil;
                if (!b.PlayerControlled && b.Body != null && !soldierBlindedNow)
                {
                    bool isDownOrKneeling = b.Body.Phase != ActiveRagdollPhase.Walking || b.Body.KneelingHeld || b.Body.Prone;
                    canCower = isDownOrKneeling || b.Severity >= 0.14f
                        || st.Anatomy.LeftLegOrKneeBroken || st.Anatomy.RightLegOrKneeBroken || st.Anatomy.LegsParalyzed
                        || st.Anatomy.LeftArmBroken || st.Anatomy.RightArmBroken;
                    if (canCower)
                    {
                        bool holdingReady = b.Body.Armed && b.Body.Rifle != null && !b.Body.Rifle.Empty && b.Captive == CombatBrain.Captivity.None;
                        if (holdingReady && !st.Anatomy.RightArmBroken && !st.Anatomy.ArmsParalyzed)
                        {
                            if (st.Traits.Archetype == BotArchetype.Fanatic || st.Traits.Archetype == BotArchetype.Vengeful)
                                canCower = false;
                            else if (b.Severity < 0.42f && b.Body.Phase == ActiveRagdollPhase.Walking && !b.Body.KneelingHeld && !b.Body.Prone)
                                canCower = false;
                        }
                    }
                }

                Vector3 myEyePos = pos + Vector3.up * 1.35f;
                Vector3 myLookFwd = b.transform.forward;
                if (canCower) GetObserverEyeAndForward(b, out myEyePos, out myLookFwd);

                // Check Player camera/rifle aim first so wounded bots cower & shield face ONLY when they actually see or hear the player approaching!
                BattleDirector bd = BattleDirector.Instance;
                if (canCower && bd != null && bd.Mode == BattleDirector.ViewMode.Possessed && bd.Possessed != null && bd.Possessed.Alive && bd.Possessed.Team != t)
                {
                    Vector3 pEye = bd.View != null ? bd.View.transform.position : (SafePos(bd.Possessed) + Vector3.up * 1.5f);
                    Vector3 pFwd = bd.View != null ? bd.View.transform.forward : bd.Possessed.transform.forward;
                    Vector3 toMe = myChestPos - pEye;
                    float pDist = toMe.magnitude;
                    if (pDist < 19.5f && pDist > 0.25f)
                    {
                        bool los = HasClearThreatLineOfSight(pEye, myChestPos);
                        float myViewAngle = Vector3.Angle(myLookFwd, (pEye - myEyePos));
                        if (VoicePerceptionModel.CanVisuallySpotTarget(true, IsSoldierConscious(b), false, myViewAngle, pDist, 95f, 19.5f, los, closeProximityOverrideM: 3.2f))
                        {
                            nearestThreat = pDist;
                            threatAimSrc = pEye;
                            if (pDist <= 7.8f) enemyClose = true;
                            if (Vector3.Angle(pFwd, toMe / pDist) <= 17.5f) enemyAiming = true;
                        }
                    }
                }

                for (int k = 0; k < queryScratch.Count; k++)
                {
                    CombatBrain o = queryScratch[k];
                    if (o == null || o == b || !o.Alive || o.Captive != CombatBrain.Captivity.None) continue;
                    Vector3 oPos = SafePos(o);
                    float sqr = (oPos - pos).sqrMagnitude;
                    if (o.Team == t)
                    {
                        if (sqr < 28f * 28f) nearbyAllies++;
                        if (sqr < 24f * 24f && o.Body != null && o.Body.Armed) armedAllies24++;
                    }
                    else
                    {
                        if (IsAwareOf(b, o, sqr))
                        {
                            if (sqr < 34f * 34f) nearbyEnemies++;
                            if (sqr < 30f * 30f) enemies30++;
                        }
                        bool oArmedActive = o.Body != null && o.Body.Armed && o.Body.Phase == ActiveRagdollPhase.Walking;
                        if (oArmedActive)
                        {
                            if (sqr < 16f * 16f) closeEnemies16++;
                            float dEnemy = Mathf.Sqrt(sqr);
                            if (dEnemy < nearestEnemyDistAll) nearestEnemyDistAll = dEnemy;

                            if (isCaptiveNow && sqr < 18f * 18f)
                            {
                                Vector3 gEye = (o.Body.Body != null && o.Body.Body.Head != null && o.Body.Body.Head.Body != null)
                                    ? o.Body.Body.Head.Body.position : (oPos + Vector3.up * 1.45f);
                                bool hasLos = HasClearThreatLineOfSight(gEye, myChestPos);
                                if (hasLos)
                                {
                                    if (dEnemy < nearestGuard18Dist)
                                    {
                                        nearestGuard18Dist = dEnemy;
                                        nearestGuard18 = o;
                                    }
                                    if (dEnemy <= 10f && o != trackedCaptorForScan)
                                    {
                                        activeGuards10WithLos++;
                                    }
                                }
                            }
                        }
                        if (canCower && sqr < 19f * 19f && o.Body != null && o.Body.Armed)
                        {
                            float d = Mathf.Sqrt(sqr);
                            Vector3 oEye = (o.Body.Body != null && o.Body.Body.Head != null) ? o.Body.Body.Head.Body.position : (oPos + Vector3.up * 1.45f);
                            Vector3 toMe = myChestPos - oEye;
                            bool aimedByAi = o.Enemy == b || (o.Body.Rifle != null && Vector3.Angle(o.Body.Rifle.transform.forward, toMe) < 18f);
                            if (d < 7.8f || aimedByAi)
                            {
                                bool los = HasClearThreatLineOfSight(oEye, myChestPos);
                                float myViewAngle = Vector3.Angle(myLookFwd, (oEye - myEyePos));
                                if (VoicePerceptionModel.CanVisuallySpotTarget(true, IsSoldierConscious(b), false, myViewAngle, d, 95f, 19.0f, los, closeProximityOverrideM: 3.2f))
                                {
                                    if (d < nearestThreat) { nearestThreat = d; threatAimSrc = oEye; }
                                    if (d <= 7.8f) enemyClose = true;
                                    if (aimedByAi) enemyAiming = true;
                                }
                            }
                        }
                    }
                }
                st.NearestThreatDist = nearestThreat;
                st.EnemyApproachingClose = enemyClose;
                st.EnemyAimingAtMe = enemyAiming;
                if (enemyClose || enemyAiming) st.ThreatAimSourceWorld = threatAimSrc;

                // Step Squad Tactical Intel Memory (rapid 7-13s decay + distraction forgetting!)
                if (st.SquadIntel.CurrentReport.Active)
                {
                    bool hadReport = true;
                    Vector3 est = ToUnity(st.SquadIntel.CurrentReport.EstimatedPos);
                    float estDist = Vector3.Distance(pos, est);
                    bool directEnemy = b.Enemy != null && b.EnemyVisible;
                    bool distractedByFire = b.Suppression > 0.44f || (b.Body != null && Time.time - b.Body.LastAttackTime < 1.8f);
                    bool heardCloser = false;
                    if (TacticalReflectionCache.BrainHeardTimeRef != null && TacticalReflectionCache.BrainHeardAtRef != null
                        && Time.time - TacticalReflectionCache.BrainHeardTimeRef(b) < 2.0f)
                    {
                        Vector3 hAt = TacticalReflectionCache.BrainHeardAtRef(b);
                        if ((hAt - est).sqrMagnitude > 100f && Vector3.Distance(pos, hAt) < estDist * 0.6f)
                            heardCloser = true;
                    }
                    bool lookingClear = false;
                    if (!directEnemy && estDist < 36f && b.Body != null && b.Body.Body != null && b.Body.Body.Head != null)
                    {
                        Vector3 headP = b.Body.Body.Head.Body.position;
                        Vector3 toEst = est + Vector3.up * 1.0f - headP;
                        if (Vector3.Angle(b.Body.Body.Head.transform.forward, toEst) < 38f
                            && !Physics.Linecast(headP, est + Vector3.up * 1.0f, -261, QueryTriggerInteraction.Ignore))
                        {
                            lookingClear = true;
                        }
                    }

                    st.LastSquadReport = st.SquadIntel.StepMemory(dt, Time.time, ToSim(pos), directEnemy, distractedByFire, heardCloser, lookingClear);
                    if (hadReport && !st.LastSquadReport.Active)
                    {
                        TacticalTelemetry.SquadIntelForgottenEvents++;
                        // Expire stale heardTime so vanilla CombatBrain stops investigating the cleared/forgotten spot!
                        if (TacticalReflectionCache.BrainHeardTimeRef != null && TacticalReflectionCache.BrainHeardAtRef != null)
                        {
                            Vector3 curHeard = TacticalReflectionCache.BrainHeardAtRef(b);
                            if ((curHeard - est).sqrMagnitude < 25f)
                            {
                                TacticalReflectionCache.BrainHeardTimeRef(b) = Time.time - 30f;
                            }
                        }
                    }
                }

                CoverPoint cp = GetVanillaCover(b);
                bool inCover = cp != null && (cp.Position - pos).sqrMagnitude < 2.6f * 2.6f;
                bool cmdNear = hasCmd[t] && (cmdPos[t] - pos).sqrMagnitude < 38f * 38f;

                // 1. Medical sync & step
                if (medOn && b.Body != null && b.Body.Vitals != null)
                {
                    st.Medical.SyncExternalBloodLoss(b.Body.Vitals.BloodLost, b.Body.Body != null && b.Body.Body.Dead);
                    bool exposed = !inCover && nearbyEnemies > 0;
                    st.LastMedical = st.Medical.Step(dt, exposed, inCover);
                    // Propagate extra severe shock gently into physiology if unstabilized
                    if (st.LastMedical.HasUncontrolledArterialBleed && b.Body.Vitals.BloodLost < st.LastMedical.BloodLostMl)
                    {
                        b.Body.Vitals.Bleed(Mathf.Min(18f * dt, st.LastMedical.BloodLostMl - b.Body.Vitals.BloodLost));
                    }
                }

                // 2. Suppression sync & step
                if (supOn)
                {
                    st.Suppression.SyncExternalLevel(b.Suppression);
                    float morale01 = st.Morale.Morale * 0.01f;
                    st.LastSuppression = st.Suppression.Step(dt, inCover, cmdNear, morale01);
                    if (st.LastSuppression.Level > b.Suppression)
                    {
                        SetVanillaSuppression(b, st.LastSuppression.Level);
                    }
                    else if ((inCover || cmdNear) && b.Suppression > st.LastSuppression.Level)
                    {
                        float coverDecayRate = SuppressionModel.ComputeCoverSuppressionDecayRate(inCover, cmdNear, st.Suppression.TimeSinceLastIncoming, morale01);
                        if (coverDecayRate > 0f && !float.IsNaN(coverDecayRate) && !float.IsInfinity(coverDecayRate) && dt > 0f && !float.IsNaN(dt) && !float.IsInfinity(dt))
                        {
                            float targetSup = Mathf.MoveTowards(b.Suppression, st.LastSuppression.Level, coverDecayRate * dt);
                            if (!float.IsNaN(targetSup) && !float.IsInfinity(targetSup))
                                SetVanillaSuppression(b, targetSup);
                        }
                    }
                    bool isPinned = st.LastSuppression.Posture == SuppressionPosture.PinnedProne;
                    if (isPinned && !st.WasPinned)
                    {
                        TacticalTelemetry.SuppressionPinEvents++;
                        if (!b.PlayerControlled && b.Captive == CombatBrain.Captivity.None && !soldierBlindedNow && nearbyAllies > 0)
                        {
                            VoiceSoundManager.Instance?.TryPlaySoldierVoice(b, VoiceCategory.SuppressionPinned);
                        }
                    }
                    st.WasPinned = isPinned;
                }

                // Apply delayed squad role / plan propagation cleanly
                if (st.PendingRoleApplyAt > 0f && Time.time >= st.PendingRoleApplyAt)
                {
                    st.Role = st.PendingRole;
                    st.PendingRoleApplyAt = -100f;
                }

                // Step subjective soldier world-model (AlertLevel + BeliefState) & scale new-target reaction time!
                bool hasDirectEnemySight = b.Enemy != null && b.Enemy.Alive && b.EnemyVisible;
                if (hasDirectEnemySight)
                {
                    st.Belief.ObserveDirectSight(ToSim(SafePos(b.Enemy)), Math.Max(1, nearbyEnemies), Time.time);
                }
                else if (st.SquadIntel.CurrentReport.Active)
                {
                    st.Belief.ObserveSquadIntel(
                        st.SquadIntel.CurrentReport.EstimatedPos,
                        st.SquadIntel.CurrentReport.UncertaintyRadiusM,
                        st.SquadIntel.CurrentReport.EstimatedEnemyCount,
                        Time.time);
                }
                bool clearedBelievedSpot = false;
                if (!hasDirectEnemySight && st.Belief.State.HasThreatBelief && b.Body != null && b.Body.Body != null && b.Body.Body.Head != null)
                {
                    Vector3 bPos = ToUnity(st.Belief.State.BelievedEnemyPos);
                    Vector3 hp = b.Body.Body.Head.Body.position;
                    Vector3 toB = bPos + Vector3.up * 0.9f - hp;
                    if (toB.sqrMagnitude < 30f * 30f && Vector3.Angle(b.Body.Body.Head.transform.forward, toB) < 35f
                        && !Physics.Linecast(hp, bPos + Vector3.up * 0.9f, -261, QueryTriggerInteraction.Ignore))
                    {
                        clearedBelievedSpot = true;
                    }
                }
                bool underFireNow = b.Suppression > 0.28f || (b.Body != null && (Time.time - b.Body.LastAttackTime) < 1.8f);
                st.LastBelief = st.Belief.Step(dt, Time.time, ToSim(pos), hasDirectEnemySight, underFireNow, clearedBelievedSpot, st.Traits.Discipline);

                // Track individual reaction delay when spotting a brand-new enemy (modulated by AlertLevel!)
                int curEnemyId = (b.Enemy != null && b.Enemy.Alive) ? b.Enemy.GetInstanceID() : 0;
                if (curEnemyId != 0 && curEnemyId != st.LastSpottedEnemyId)
                {
                    st.LastSpottedEnemyId = curEnemyId;
                    float alertReactMult = st.LastBelief.ReactionDelayMultiplier > 0.1f ? st.LastBelief.ReactionDelayMultiplier : 1.0f;
                    st.ReactionReadyAt = Time.time + st.Skills.ReactionDelaySec * alertReactMult;
                }
                else if (curEnemyId == 0)
                {
                    st.LastSpottedEnemyId = 0;
                }

                // Individual tactical reload habit: disciplined soldiers reload in cover <= TacticalReloadThreshold01 (e.g. 30% mag)
                if (!b.PlayerControlled && b.Captive == CombatBrain.Captivity.None
                    && b.Body != null && b.Body.Armed && b.Body.Rifle != null && !b.Body.Rifle.Launcher
                    && !b.Reloading && st.Skills.TacticalReloadThreshold01 > 0.05f
                    && inCover && (Time.time - b.Body.LastAttackTime) > 1.2f && b.Suppression < 0.65f)
                {
                    CarriedRifle r = b.Body.Rifle;
                    int cap = r.Def != null ? r.Def.Magazine : 30;
                    if (cap >= 8 && r.Rounds > 0 && r.SpareRounds > 0 && (r.Rounds / (float)cap) <= st.Skills.TacticalReloadThreshold01)
                    {
                        if (MiBrainTacticalReload != null)
                        {
                            try { MiBrainTacticalReload.Invoke(b, null); }
                            catch (Exception ex) { ModDiagnostics.LogCaught("TacticalMgr.TacticalReload", ex); }
                        }
                    }
                }

                // Combat action voice callouts: reloading, mag dry, low ammo, threat sniper, CQB room clear
                bool reloadingNow = b.Reloading;
                CarriedRifle activeRifle = (b.Body != null && b.Body.Rifle != null && !b.Body.Rifle.Launcher) ? b.Body.Rifle : null;
                bool magDryNow = activeRifle != null && activeRifle.Empty;
                int capMag = activeRifle != null && activeRifle.Def != null ? Math.Max(8, activeRifle.Def.Magazine) : 30;
                bool lowAmmoNow = activeRifle != null && activeRifle.SpareRounds <= capMag && (activeRifle.Rounds + activeRifle.SpareRounds) > 0;
                if (!b.PlayerControlled && b.Captive == CombatBrain.Captivity.None && nearbyAllies > 0)
                {
                    if (reloadingNow && !st.WasReloading && (b.Enemy != null || b.Suppression > 0.14f))
                    {
                        VoiceSoundManager.Instance?.TryPlaySoldierVoice(b, VoiceCategory.ReloadingCoverMe);
                    }
                    else if (magDryNow && !st.WasMagEmpty && b.Enemy != null)
                    {
                        VoiceSoundManager.Instance?.TryPlaySoldierVoice(b, VoiceCategory.MagEmpty);
                    }
                    else if (lowAmmoNow && !st.WasLowAmmo && b.Enemy != null)
                    {
                        VoiceSoundManager.Instance?.TryPlaySoldierVoice(b, VoiceCategory.LowAmmo);
                    }
                    else if (b.Enemy != null && b.Enemy.Alive && b.Enemy.Duty == CombatBrain.Role.Sniper && st.LastSpottedEnemyId == b.Enemy.GetInstanceID() && (Time.time - st.ReactionReadyAt) >= 0f && (Time.time - st.ReactionReadyAt) < 0.35f)
                    {
                        VoiceSoundManager.Instance?.TryPlaySoldierVoice(b, VoiceCategory.ThreatSniper);
                    }
                    else if (inCover && b.Enemy == null && nearbyEnemies == 0 && b.Body != null
                        && (Time.time - b.Body.LastAttackTime) >= 2.8f && (Time.time - b.Body.LastAttackTime) <= 5.2f
                        && (Time.time - st.LastRoomClearCallAt) > 16f)
                    {
                        st.LastRoomClearCallAt = Time.time;
                        VoiceSoundManager.Instance?.TryPlaySoldierVoice(b, VoiceCategory.CqbRoomClear);
                    }
                }
                st.WasReloading = reloadingNow;
                st.WasMagEmpty = magDryNow;
                st.WasLowAmmo = lowAmmoNow;

                // 3. Morale step
                if (morOn && !b.PlayerControlled && b.Captive == CombatBrain.Captivity.None)
                {
                    // Told by the squad: he knows there is somebody, not how many.
                    if (nearbyEnemies == 0 && st.SquadIntel.CurrentReport.Active)
                    {
                        SimVec3 told = st.SquadIntel.CurrentReport.EstimatedPos;
                        float tx = told.X - pos.x, tz = told.Z - pos.z;
                        if (tx * tx + tz * tz < 40f * 40f) nearbyEnemies = 1;
                    }
                    bool surroundedNow = nearbyEnemies >= 3 && nearbyAllies <= 1;
                    st.Memory.StepSurrounded(dt, surroundedNow);
                    bool isFlanked = false;
                    if (b.Enemy != null && b.Body != null && b.Body.Body != null && b.Body.Body.Chest != null)
                    {
                        Vector3 fwd = b.Body.Body.Chest.transform.forward; fwd.y = 0f;
                        Vector3 toEnemy = PerceivedEnemyPos(b) - pos; toEnemy.y = 0f;
                        if (fwd.sqrMagnitude > 0.01f && toEnemy.sqrMagnitude > 1f)
                            isFlanked = Vector3.Angle(fwd, toEnemy) > 105f;
                    }
                    bool outOfAmmo = b.Body != null && b.Body.Rifle != null && b.Body.Rifle.Empty;

                    float sev = b.Severity;
                    if (sev > st.LastSeverity + 0.08f)
                    {
                        st.Morale.OnWounded(sev - st.LastSeverity);
                    }
                    st.LastSeverity = sev;

                    var ctx = new MoraleContext
                    {
                        Suppression = supOn ? st.LastSuppression.Level : b.Suppression,
                        InjurySeverity = sev,
                        NearbyAliveAllies = nearbyAllies,
                        NearbyVisibleEnemies = nearbyEnemies,
                        InCover = inCover,
                        CommanderAliveNearby = cmdNear,
                        IsFlanked = isFlanked,
                        OutOfAmmo = outOfAmmo,
                        SquadAverageMorale = TeamAverageMorale[t]
                    };
                    st.LastMorale = st.Morale.Step(dt, in ctx);
                    sumMorale[t] += st.LastMorale.Morale;
                    cntMorale[t]++;

                    // Advanced Personality & Situational Assessment
                    float nearestEnemyDist = b.Enemy != null ? Vector3.Distance(pos, PerceivedEnemyPos(b)) : (enemies30 > 0 ? 18f : 999f);
                    bool enemyWeak = b.Enemy != null && b.EnemyVisible && (b.Enemy.Suppression > 0.55f || b.Enemy.Reloading || b.Enemy.Severity > 0.4f);
                    // Schmitt-trigger hysteresis on InCloseQuarters (17.5m enter / 23.0m exit) prevents 20m boundary jitter!
                    st.WasInCloseQuarters = st.WasInCloseQuarters ? (nearestEnemyDist < 23.0f) : (nearestEnemyDist < 17.5f);
                    // The one he is fighting counts even beyond the 34 m circle; otherwise every option except holding is ruled out.
                    int knownEnemies = nearbyEnemies;
                    if (knownEnemies == 0 && b.Enemy != null && b.Enemy.Alive
                        && (b.EnemyVisible || (TacticalReflectionCache.BrainEnemySeenAtRef != null && Time.time - TacticalReflectionCache.BrainEnemySeenAtRef(b) < 8f)))
                    {
                        knownEnemies = 1;
                    }
                    var sit = new SituationInput
                    {
                        Morale = st.LastMorale.Morale,
                        Suppression = supOn ? st.LastSuppression.Level : b.Suppression,
                        InjurySeverity = sev,
                        NearbyAllies = nearbyAllies,
                        NearbyEnemies = knownEnemies,
                        NearestEnemyDist = nearestEnemyDist,
                        HasCover = inCover,
                        HasGrenades = b.Grenades > 0,
                        OutOfAmmo = outOfAmmo,
                        Unarmed = b.Body == null || !b.Body.Armed,
                        EnemySuppressedOrReloading = enemyWeak,
                        InCloseQuarters = st.WasInCloseQuarters
                    };
                    bool hadPrevCommit = st.IntentCommitment.HasCommitted;
                    TacticalIntent prevCommitted = st.IntentCommitment.CommittedIntent;
                    st.LastDecision = BotPersonalityModel.EvaluateSituationWithCommitment(
                        in st.Traits, st.Memory, in st.Skills, ref st.IntentCommitment, in sit, Time.time, st.InstanceId, useSoftmax: true);
                    bool switchedIntent = hadPrevCommit && st.IntentCommitment.CommittedIntent != prevCommitted;
                    TacticalTelemetry.RecordUtilityIntent((int)st.LastDecision.Intent, switchedIntent);
                    if (sit.NearbyEnemies == 0) TacticalTelemetry.UtilityNoContactEvaluations++;
                    if (Time.time >= st.HitReactionUntil)
                    {
                        st.CurrentEmotion = st.LastDecision.Emotion;
                    }

                    // Fight-to-the-Death (witnessed POW execution): suppress panic paralysis and turn into fierce last stand!
                    if (st.LastDecision.Intent == TacticalIntent.FightToTheDeath)
                    {
                        if (TacticalReflectionCache.BrainPanicUntilRef != null) TacticalReflectionCache.BrainPanicUntilRef(b) = 0f;
                        st.WasPanicked = false;
                        st.HasWithdrawGoal = false;
                        if (b.Body != null && b.Body.Vitals != null) b.Body.Vitals.Stress(0.95f);
                    }
                    else if (st.LastMorale.State == MoraleState.Panicked)
                    {
                        // Reserve SetVanillaPanicUntil strictly for true MoraleState.Panicked!
                        TeamPanickedCount[t]++;
                        st.HasWithdrawGoal = false;
                        SetVanillaPanicUntil(b, Time.time + 3.5f);
                        if (!st.WasPanicked)
                        {
                            TacticalTelemetry.MoralePanicEvents++;
                            for (int k = 0; k < queryScratch.Count; k++)
                            {
                                CombatBrain ally = queryScratch[k];
                                if (ally != null && ally != b && ally.Alive && ally.Team == t && (SafePos(ally) - pos).sqrMagnitude < 16f * 16f)
                                {
                                    GetState(ally).Morale.OnAllyRoutedNearby();
                                }
                            }
                        }
                        st.WasPanicked = true;
                    }
                    else if (st.LastDecision.Intent == TacticalIntent.TacticalWithdraw)
                    {
                        // Controlled fighting withdrawal toward rear cover/allies while facing threat (NO blind vanilla panic!)
                        st.WasPanicked = false;
                        bool needWithdrawGoal = !st.HasWithdrawGoal || Time.time >= st.WithdrawGoalUntil || FlatDist(pos, st.WithdrawGoal) < 2.2f;
                        if (needWithdrawGoal)
                        {
                            Vector3 threatPos = b.Enemy != null ? PerceivedEnemyPos(b)
                                : (TacticalReflectionCache.BrainEnemyLastSeenRef != null ? TacticalReflectionCache.BrainEnemyLastSeenRef(b) : pos + b.transform.forward * 14f);
                            if (TryComputeWithdrawGoal(b, pos, threatPos, out Vector3 wGoal))
                            {
                                st.WithdrawGoal = wGoal;
                                st.HasWithdrawGoal = true;
                                st.WithdrawGoalUntil = Time.time + 2.8f;
                                if (nearbyAllies > 0 && b.Enemy != null)
                                {
                                    VoiceSoundManager.Instance?.TryPlaySoldierVoice(b, VoiceCategory.CoveringRetreat);
                                }
                            }
                            else
                            {
                                st.HasWithdrawGoal = false;
                            }
                        }
                    }
                    else
                    {
                        st.WasPanicked = false;
                        st.HasWithdrawGoal = false;
                    }

                    // Situational grenade decision — strictly governed by GrenadeDisciplineModel (NO opening spam!)
                    if (st.LastDecision.WantThrowGrenade && b.Grenades > 0 && b.Enemy != null && b.Enemy.Alive
                        && b.Body != null && !b.Body.Throwing
                        && TacticalReflectionCache.BrainThrowGrenade != null)
                    {
                        Vector3 enemyPos = PerceivedEnemyPos(b);
                        bool targetInCover = GetVanillaCover(b.Enemy) != null;
                        if (CanThrowTacticalGrenade(b, enemyPos, clusterCount: 2, inCover: targetInCover, out _))
                        {
                            st.LastSituationalGrenadeAt = Time.time;
                            try { TacticalReflectionCache.BrainThrowGrenade(b, enemyPos); }
                            catch (Exception ex) { ModDiagnostics.LogCaught("TacticalMgr.TacticalGrenade", ex); }
                        }
                    }

                    // Commander / high-resolve leader rally aura ("Не сдаваться!") when nearby allies are shaken
                    bool isLeader = b.Duty == CombatBrain.Role.Commander
                        || (st.Traits.Archetype == BotArchetype.Stoic && st.Traits.Courage > 0.75f);
                    if (isLeader && Time.time >= st.NextCommanderRallyAt && st.Morale.Morale > 45f && enemies30 > 0)
                    {
                        if (TeamAverageMorale[t] < 68f || st.LastSuppression.Level > 0.35f)
                        {
                            TriggerCommanderRallyAura(b, pos);
                        }
                    }
                }

                // 3b. Active surrender hesitation standoff resolution (drop weapon vs snap back to fight)
                if (st.SurrenderStage == SurrenderPhase.Hesitating && b.Captive == CombatBrain.Captivity.None
                    && ModConfig.EnablePrisonerOverhaul.Value && !b.PlayerControlled)
                {
                    StepSurrenderHesitation(b, st, pos);
                }

                // 4. Deep Prisoner Liberation / Return-to-Combat check
                if (b.Captive != CombatBrain.Captivity.None && ModConfig.EnablePrisonerOverhaul.Value)
                {
                    // Secured rear-camp POWs (delivered by escort via Arrive -> Captivity.Held with b.Captor == null
                    // and escort still alive) stay held unless armed friendlies reach them OR no enemies remain nearby!
                    bool captorWasKilled = (st.OriginalCaptor != null && (!st.OriginalCaptor.Alive || st.OriginalCaptor.Captive != CombatBrain.Captivity.None))
                        || (b.Captor != null && (!b.Captor.Alive || b.Captor.Captive != CombatBrain.Captivity.None));
                    if (b.Captor != null && (!b.Captor.Alive || b.Captor.Captive != CombatBrain.Captivity.None))
                    {
                        b.Captor = null;
                    }
                    bool sectorClearedByAllies = armedAllies24 > 0 && closeEnemies16 == 0 && activeGuards10WithLos == 0 && !st.TargetedByFriendlyCommissar;
                    bool securedRearCampPow = b.Captive == CombatBrain.Captivity.Held
                        && st.PlayerCaptor == null
                        && b.Captor == null
                        && !captorWasKilled
                        && !sectorClearedByAllies
                        && enemies30 > 0
                        && (st.PowCommand == PrisonerCommand.None || st.PowCommand == PrisonerCommand.MarchToRearPowPoint);
                    if (!st.TargetedByFriendlyCommissar && (!securedRearCampPow || armedAllies24 > 0 || captorWasKilled))
                    {
                        CombatBrain curCaptor = (st.PlayerCaptor != null && st.PlayerCaptor.Alive) ? st.PlayerCaptor : b.Captor;
                        if (curCaptor != null)
                        {
                            if (st.OriginalCaptor != curCaptor)
                            {
                                st.OriginalCaptor = curCaptor;
                                st.CaptorWasAlive = curCaptor.Alive && curCaptor.Captive == CombatBrain.Captivity.None;
                                st.CaptorNeutralizedAt = -100f;
                            }
                        }
                        else if (st.OriginalCaptor == null && nearestGuard18 != null)
                        {
                            st.OriginalCaptor = nearestGuard18;
                            st.CaptorWasAlive = true;
                            st.CaptorNeutralizedAt = -100f;
                        }

                        CombatBrain trackedCaptor = curCaptor != null ? curCaptor : st.OriginalCaptor;
                        bool captorAlive = trackedCaptor != null && trackedCaptor.Alive && trackedCaptor.Captive == CombatBrain.Captivity.None;
                        bool captorIncap = trackedCaptor != null && (!captorAlive
                            || (trackedCaptor.Body != null && (trackedCaptor.Body.Phase == ActiveRagdollPhase.OnGround
                                || trackedCaptor.Body.Phase == ActiveRagdollPhase.Falling
                                || trackedCaptor.Body.Phase == ActiveRagdollPhase.Collapsing
                                || (trackedCaptor.Body.Vitals != null && trackedCaptor.Body.Vitals.Consciousness < 0.35f))));
                        float captorDist = (trackedCaptor != null && trackedCaptor.Alive) ? Vector3.Distance(pos, SafePos(trackedCaptor)) : 999f;

                        if (st.CaptorWasAlive && (!captorAlive || captorIncap))
                        {
                            st.CaptorWasAlive = false;
                            st.CaptorNeutralizedAt = Time.time;
                        }
                        else if (captorAlive && !captorIncap)
                        {
                            st.CaptorWasAlive = true;
                        }

                        bool captorGuarding = captorAlive && !captorIncap && captorDist <= 18f;
                        if (!captorGuarding && activeGuards10WithLos == 0)
                        {
                            st.UnguardedSeconds += dt;
                            if (st.CaptorNeutralizedAt > 0f && Time.time - st.CaptorNeutralizedAt < 2.0f)
                            {
                                st.UnguardedSeconds = Mathf.Max(st.UnguardedSeconds, Time.time - st.CaptorNeutralizedAt);
                            }
                            if (sectorClearedByAllies)
                            {
                                st.UnguardedSeconds = Mathf.Max(st.UnguardedSeconds, 1.0f);
                            }
                        }
                        else
                        {
                            st.UnguardedSeconds = 0f;
                        }

                        CarriedRifle nearLoose = WeaponDropPickupSystem.FindNearestLooseWeapon(pos, 10.5f);
                        bool hasConcealed = !st.CompletelyDisarmed && ((b.Sidearm != null && !b.Sidearm.Empty) || b.Grenades > 0);
                        bool recentlySurrenderedNoCaptor = !captorAlive && !captorWasKilled && !sectorClearedByAllies
                            && st.OriginalCaptor == null && (Time.time - st.SurrenderedAt) < 4.5f;
                        var libDec = PrisonerModel.EvaluatePrisonerLiberation(new PrisonerLiberationInput
                        {
                            Archetype = st.Traits.Archetype,
                            PowCommand = st.PowCommand,
                            Perfidy = st.Perfidy,
                            RecentlySurrenderedWithoutCaptor = recentlySurrenderedNoCaptor,
                            CaptorAlive = captorAlive,
                            CaptorIncapacitated = captorIncap,
                            CaptorDist = captorDist,
                            ActiveGuardsWithin10mWithLos = activeGuards10WithLos,
                            CloseEnemiesWithin16m = closeEnemies16,
                            NearbyArmedAlliesWithin24m = armedAllies24,
                            NearestEnemyDist = nearestEnemyDistAll < 999f ? nearestEnemyDistAll : 999f,
                            UnguardedSeconds = st.UnguardedSeconds,
                            HasLooseWeaponWithin10m = nearLoose != null,
                            HasConcealedWeapon = hasConcealed,
                            InjurySeverity = b.Severity,
                            WitnessedPowExecution = st.Memory.WitnessedPowExecution,
                            HandsBound = st.HandsBound,
                            TreatedByCaptor = st.TreatedByCaptor
                        });

                        if (libDec.ShouldLiberate)
                        {
                            LiberatePrisoner(b, st, pos, libDec, nearLoose);
                        }
                    }
                }

                // 5. Anti-stuck monitor for moving AI
                if (antiStuckOn && !b.PlayerControlled && b.Body != null)
                {
                    UpdateAntiStuck(b, st, pos, dt);
                }
                st.StyleRuntime?.Apply(b);
            }

            for (int t = 0; t < 2; t++)
            {
                if (cntMorale[t] > 0) TeamAverageMorale[t] = sumMorale[t] / cntMorale[t];
            }

            // Periodically prune destroyed instance IDs so dictionary never grows unbounded
            if (states.Count > all.Count + 40)
            {
                aliveIdsScratch.Clear();
                for (int i = 0; i < all.Count; i++) if (all[i] != null) aliveIdsScratch.Add(all[i].GetInstanceID());
                pruneIds.Clear();
                foreach (int key in states.Keys) if (!aliveIdsScratch.Contains(key)) pruneIds.Add(key);
                for (int i = 0; i < pruneIds.Count; i++) states.Remove(pruneIds[i]);
            }
        }

        private static CarriedRifle FindOwnRecoverableWeapon(CombatBrain b, out bool isSlung)
        {
            isSlung = false;
            ArenaTarget body = b.Body;
            if (body == null) return null;

            CarriedRifle cur = body.Rifle;
            if (cur != null && cur.Owner == body && cur.gameObject.activeInHierarchy)
            {
                if (cur.Slung) { isSlung = true; return cur; }
                if (cur.Stowed && !cur.Holstered) return cur;
            }

            CarriedRifle c = b.Primary;
            if (c != null && c != cur && c.Owner == body && c.gameObject.activeInHierarchy)
            {
                if (c.Slung) { isSlung = true; return c; }
                if (c.Stowed && !c.Holstered) return c;
            }

            c = b.Shotgun;
            if (c != null && c != cur && c.Owner == body && c.gameObject.activeInHierarchy)
            {
                if (c.Slung) { isSlung = true; return c; }
                if (c.Stowed && !c.Holstered) return c;
            }

            c = b.Sidearm;
            if (c != null && c != cur && c.Owner == body && c.gameObject.activeInHierarchy)
            {
                if (c.Slung) { isSlung = true; return c; }
                if (c.Stowed && !c.Holstered) return c;
            }

            return null;
        }

        private static bool RecoverStuckSlungOrStowedWeapon(CombatBrain b, SoldierTacticalState st, float dt)
        {
            ArenaTarget body = b.Body;
            if (body == null || (body.Body != null && body.Body.Dead))
            {
                st.WeaponRecoverTimer = 0f;
                return false;
            }

            CarriedRifle cur = body.Rifle;
            if (cur != null && cur.Held)
            {
                st.WeaponRecoverTimer = 0f;
                return false;
            }

            // Never force-grab while downed, captive, busy with aid/drag/grenade/drone, or in a hand-blocking wound/pose state
            if (!body.CanHoldRifle
                || body.Vehicle != null
                || b.Captive != CombatBrain.Captivity.None
                || body.Phase != ActiveRagdollPhase.Walking
                || body.Throwing
                || body.PickingUp
                || body.HoldingWound
                || b.Aiding
                || b.Treating
                || b.Piloting
                || b.Dragging != null
                || b.Patient != null
                || b.Bomber != null
                || b.Drone != null
                || st.NeckWound.Active
                || st.Anatomy.ArmsParalyzed
                || st.Anatomy.RightArmBroken
                || st.LastPose.WinningState >= ExclusivePoseState.SelfAidBandaging)
            {
                st.WeaponRecoverTimer = 0f;
                return false;
            }

            CarriedRifle own = FindOwnRecoverableWeapon(b, out bool isSlung);
            if (own == null)
            {
                st.WeaponRecoverTimer = 0f;
                return false;
            }

            // For player-controlled soldiers, only auto-recover rifles stuck dangling on the shoulder sling;
            // never override deliberate empty-handed stowing.
            if (b.PlayerControlled && !isSlung)
            {
                st.WeaponRecoverTimer = 0f;
                return false;
            }

            // Give vanilla's smooth 0.6s regrab / transition first chance, then reliably recover even if
            // IsBalanced flickers, the sling snags >=1.4m on a CQB wall, or EndRescue left the gun Stowed.
            st.WeaponRecoverTimer += dt;
            float threshold = isSlung ? 1.15f : 1.60f;
            if (st.WeaponRecoverTimer < threshold)
                return true;

            st.WeaponRecoverTimer = 0f;
            try
            {
                WeaponDropPickupSystem.UnregisterDropped(own);
                own.Owner = body;
                own.Holstered = false;
                body.Rifle = own;
                if (isSlung)
                {
                    own.Restore(smooth: true);
                }
                else if (own.Stowed)
                {
                    own.Unstow();
                }

                if (b.PlayerControlled)
                {
                    WeaponModSystem.Instance?.OnWeaponSwapped(own);
                }
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("TacticalCombatManager.RecoverStuckWeapon", ex);
            }
            return true;
        }
    }
}
