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
        public WitnessMemory Memory = new WitnessMemory();
        public NeckWoundModel NeckWound = new NeckWoundModel();
        public WoundAnimationModel WoundAnim = new WoundAnimationModel();
        public AnatomyModel Anatomy = new AnatomyModel();
        public PoseArbiterModel PoseArbiter = new PoseArbiterModel();
        public SquadIntelModel SquadIntel = new SquadIntelModel();

        public SuppressionSnapshot LastSuppression;
        public MoraleSnapshot LastMorale;
        public MedicalSnapshot LastMedical;
        public SituationalDecision LastDecision = new SituationalDecision { Intent = TacticalIntent.HoldAndEngage, SpeedMult = 1.0f };
        public NeckWoundSnapshot LastNeck;
        public WoundAnimSnapshot LastWoundAnim;
        public AnatomySnapshot LastAnatomy;
        public PoseArbiterOutput LastPose;
        public SquadContactReport LastSquadReport;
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

        // Realistic ballistic plate durability (front=0, back=1)
        public readonly int[] PlateDamage = new int[2];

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
        public float FakeSurrenderStartedAt = -100f;
        public CarriedRifle AmbushScrambleWeapon;
        public CombatBrain PlayerCaptor;
        public CombatBrain OriginalCaptor;
        public bool CaptorWasAlive;
        public float CaptorNeutralizedAt = -100f;
        public Vector3 PowHoldPosition;
        public float UnguardedSeconds;
        public bool WasCaptiveBeforeDeath;
        public bool CompletelyDisarmed;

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

        // Anti-stuck tracker
        public Vector3 LastProgressPos;
        public float StuckTimer;
        public int StuckEscalation;
        public bool CurrentlyStuck;
        public float LastStuckCountedAt = -100f;
        public Vector3 ActiveDetourTarget;
        public float DetourUntil = -100f;

        // Order tracking for telemetry
        public Vector3 TrackedOrderGoal;
        public bool HasTrackedOrder;

        // Anti-spam cooldown for open-field bandaging check + cached visual look
        public float NextOpenFieldAidBlockUntil;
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
    public sealed class TacticalCombatManager : MonoBehaviour
    {
        public static TacticalCombatManager Instance { get; private set; }
        public static int ActiveBrokenArmCount { get; private set; }

        public readonly SpatialGrid<CombatBrain> SoldierGrid = new SpatialGrid<CombatBrain>(14f);
        public readonly SpatialGrid<CoverPoint> CoverGrid = new SpatialGrid<CoverPoint>(16f);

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

        private readonly float[] lastTeamGrenadeAt = new float[2] { -100f, -100f };
        private readonly float[] lastTeamDeserterExecAt = new float[2] { -100f, -100f };
        private struct GrenadeZoneRecord { public int Team; public Vector3 Target; public float Time; }
        private readonly List<GrenadeZoneRecord> recentGrenadeZones = new List<GrenadeZoneRecord>(16);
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
            lastTeamGrenadeAt[0] = lastTeamGrenadeAt[1] = -100f;
            lastTeamDeserterExecAt[0] = lastTeamDeserterExecAt[1] = -100f;
            recentGrenadeZones.Clear();
            BattleStartedAt = Time.time;
            lastCoverCount = -1;
            nextGridRebuild = 0f;
            nextTacticalStep = 0f;
            nextCoordStep = 0f;
            ActiveBrokenArmCount = 0;
            TacticalPatches.ResetObstacleMaterialCache();
            BallisticsVfxPatches.ResetCache();
            ClosePowMenu();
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
                float bravery = Mathf.Clamp(brain.Bravery + (traits.Aggression - traits.SelfPreservation) * 0.16f, 0.30f, 0.95f);
                st = new SoldierTacticalState
                {
                    InstanceId = id,
                    Team = Mathf.Clamp(brain.Team, 0, 1),
                    Traits = traits,
                    Morale = new MoraleModel(85f, bravery),
                    LastProgressPos = SafePos(brain),
                    WasAlive = brain.Alive,
                    GrenadeInitialHoldSec = GrenadeDisciplineModel.ComputeInitialHoldSeconds(id ^ (brain.Team * 131), traits.Archetype),
                    VoiceProfileId = (Mathf.Abs(id) % 6)
                };
                states[id] = st;
            }
            return st;
        }

        public bool CanThrowTacticalGrenade(CombatBrain thrower, Vector3 targetPos, int clusterCount, bool inCover, out float nextDelay)
        {
            nextDelay = 3f;
            if (thrower == null || !thrower.Alive || thrower.PlayerControlled) return true;
            if (!ModConfig.EnableTacticalCoordination.Value) return true;

            SoldierTacticalState st = GetState(thrower);
            int team = Mathf.Clamp(thrower.Team, 0, 1);
            float now = Time.time;

            // Prune stale sector entries (> 20s)
            for (int i = recentGrenadeZones.Count - 1; i >= 0; i--)
            {
                if (now - recentGrenadeZones[i].Time > 20f) recentGrenadeZones.RemoveAt(i);
            }

            float sectorAge = 999f;
            bool inFlightNear = false;
            for (int i = 0; i < recentGrenadeZones.Count; i++)
            {
                var gz = recentGrenadeZones[i];
                if (gz.Team != team) continue;
                float d = FlatDist(gz.Target, targetPos);
                if (d < 16f)
                {
                    float age = now - gz.Time;
                    if (age < sectorAge) sectorAge = age;
                }
                if (d < 10f && (now - gz.Time) < 4.5f)
                {
                    inFlightNear = true;
                }
            }

            // Friendly & civilian proximity check near blast zone
            float nearestFriendly = 999f;
            SoldierGrid.QueryRadius(targetPos.x, targetPos.z, 15f, queryScratch);
            for (int i = 0; i < queryScratch.Count; i++)
            {
                CombatBrain o = queryScratch[i];
                if (o == null || o == thrower || !o.Alive) continue;
                if (o.Team == thrower.Team)
                {
                    float d = FlatDist(SafePos(o), targetPos);
                    if (d < nearestFriendly) nearestFriendly = d;
                }
            }

            float nearestCiv = 999f;
            var civs = DummyWarMod.Civilians.CivilianManager.All;
            if (civs != null)
            {
                for (int i = 0; i < civs.Count; i++)
                {
                    var c = civs[i];
                    if (c == null || !c.Alive) continue;
                    float d = FlatDist(c.Position, targetPos);
                    if (d < nearestCiv) nearestCiv = d;
                }
            }

            Vector3 srcPos = SafePos(thrower);
            var dec = GrenadeDisciplineModel.EvaluateThrow(new GrenadeThrowInput
            {
                MatchElapsedSec = MatchElapsedSeconds,
                SoldierInitialHoldSec = st.GrenadeInitialHoldSec,
                TimeSinceOwnThrowSec = now - st.LastSituationalGrenadeAt,
                TimeSinceTeamThrowSec = now - lastTeamGrenadeAt[team],
                TimeSinceSectorThrowSec = sectorAge,
                FriendlyGrenadeInFlightNearTarget = inFlightNear,
                TargetDist = FlatDist(srcPos, targetPos),
                EnemyCountAtTarget = clusterCount,
                TargetInCoverOrBuilding = inCover,
                NearestFriendlyToTargetDist = nearestFriendly,
                NearestCivilianToTargetDist = nearestCiv,
                Archetype = st.Traits.Archetype,
                Rng01 = UnityEngine.Random.value
            });

            nextDelay = dec.NextCheckDelaySec;
            if (!dec.AllowThrow)
            {
                if (dec.Reason == "match_start_hold" || dec.Reason == "team_grenade_cooldown" || dec.Reason == "sector_grenade_cooldown")
                {
                    TacticalTelemetry.EarlyGrenadesBlocked++;
                }
                return false;
            }
            return true;
        }

        public void RecordGrenadeThrown(CombatBrain thrower, Vector3 targetPos)
        {
            if (thrower == null) return;
            int team = Mathf.Clamp(thrower.Team, 0, 1);
            float now = Time.time;
            lastTeamGrenadeAt[team] = now;
            recentGrenadeZones.Add(new GrenadeZoneRecord { Team = team, Target = targetPos, Time = now });
            SoldierTacticalState st = GetState(thrower);
            if (st != null) st.LastSituationalGrenadeAt = now;
            TacticalTelemetry.GrenadesApproved++;

            // Thrower shouts "Граната пошла!", and one enemy near the landing spot yells "ГРАНАТА! Ложись!"
            VoiceSoundManager.Instance?.TryPlaySoldierVoice(thrower, VoiceCategory.GrenadeThrow);
            SoldierGrid.QueryRadius(targetPos.x, targetPos.z, 14f, queryScratch);
            for (int i = 0; i < queryScratch.Count; i++)
            {
                CombatBrain enemy = queryScratch[i];
                if (enemy != null && enemy.Alive && enemy.Team != thrower.Team && enemy.Captive == CombatBrain.Captivity.None)
                {
                    if (VoiceSoundManager.Instance != null && VoiceSoundManager.Instance.TryPlaySoldierVoice(enemy, VoiceCategory.GrenadeWarning))
                        break;
                }
            }
        }

        public void TriggerCommanderRallyAura(CombatBrain commander, Vector3 pos)
        {
            if (commander == null || !commander.Alive) return;
            SoldierTacticalState cst = GetState(commander);
            if (cst == null || Time.time < cst.NextCommanderRallyAt) return;
            cst.NextCommanderRallyAt = Time.time + 14f;

            SoldierGrid.QueryRadius(pos.x, pos.z, 28f, queryScratch);
            int rallied = 0;
            for (int i = 0; i < queryScratch.Count; i++)
            {
                CombatBrain ally = queryScratch[i];
                if (ally == null || !ally.Alive || ally.Team != commander.Team || ally.Captive != CombatBrain.Captivity.None) continue;
                SoldierTacticalState ast = GetState(ally);
                if (ast == null) continue;
                ast.CommanderRallyUntil = Time.time + 15f;
                if (ast.Morale.Morale < 65f)
                {
                    ast.Morale.OnObjectiveCaptured();
                    rallied++;
                }
            }
            if (rallied > 0)
            {
                TacticalTelemetry.CommanderRallies++;
                VoiceSoundManager.Instance?.TryPlaySoldierVoice(commander, VoiceCategory.CommanderNoSurrender);
            }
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

        public void RecordKillzone(int victimTeam, Vector3 pos, float weight = 1.0f)
        {
            int t = Mathf.Clamp(victimTeam, 0, 1);
            var list = Killzones[t];
            if (list.Count >= 24) list.RemoveAt(0);
            list.Add(new KillzoneEntry { Position = ToSim(pos), Timestamp = Time.time, DangerWeight = weight });
        }

        public void NotifyTeamObjectiveCaptured(int team)
        {
            var all = CombatBrain.All;
            for (int i = 0; i < all.Count; i++)
            {
                CombatBrain b = all[i];
                if (b != null && b.Alive && b.Team == team)
                {
                    GetState(b).Morale.OnObjectiveCaptured();
                }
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
            }
            wasEditingLastFrame = editing;

            HandlePlayerPrisonerInput();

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

        // =========================================================================
        //  UNIFIED PROCEDURAL WOUND ANIMATIONS (Femoral Artery, Gut, Chest, Arm, Helmet)
        // =========================================================================
        public void TriggerWoundAnimation(
            ArenaTarget target,
            HitZone zone,
            Vector3 worldPoint,
            Vector3 outwardNormal,
            Vector3 shotDir,
            float energy,
            bool helmetStopped)
        {
            if (!ModConfig.EnableDetailedWoundAnimations.Value) return;
            if (target == null || target.Brain == null || target.Body == null) return;
            if (PlayerSandboxController.IsProtectedPlayer(target)) return;

            RagdollBody rag = target.Body;
            bool isHead = zone != null && zone.Region == BodyRegion.Head && rag.Head != null;
            bool isChest = zone != null && zone.Region == BodyRegion.Chest && rag.Chest != null;
            bool isPelvis = zone != null && zone.Region == BodyRegion.Pelvis;
            bool isThigh = zone != null && zone.Region == BodyRegion.Thigh;
            bool isShinOrFoot = zone != null && (zone.Region == BodyRegion.Shin || zone.Region == BodyRegion.Foot);
            bool isArm = zone != null && (zone.Region == BodyRegion.UpperArm || zone.Region == BodyRegion.Forearm || zone.Region == BodyRegion.Hand);

            float headY = isHead ? rag.Head.transform.InverseTransformPoint(worldPoint).y : 0f;
            float chestY = isChest ? rag.Chest.transform.InverseTransformPoint(worldPoint).y : 0f;

            bool hitArtery = (target.LastOrgans & Organ.Artery) != 0;
            bool hitLungOrHeart = (target.LastOrgans & (Organ.LeftLung | Organ.RightLung | Organ.Heart | Organ.Liver)) != 0;
            bool hitGut = (target.LastOrgans & Organ.Gut) != 0;

            WoundAnimKind kind = WoundAnimationModel.ClassifyHit(
                isHead, headY, isChest, chestY, isPelvis, isThigh, isShinOrFoot, isArm,
                hitArtery, hitLungOrHeart, hitGut, helmetStopped, energy);

            if (kind == WoundAnimKind.None || kind == WoundAnimKind.NeckArtery)
                return; // NeckArtery is driven with full bespoke precision by TriggerNeckWound

            int side = GetLimbSide(rag, zone);

            SoldierTacticalState st = GetState(target.Brain);
            st.WoundAnim.Trigger(kind, energy, side);
            st.WoundTargetZone = zone;
            if (zone != null)
            {
                st.WoundLocalPoint = zone.transform.InverseTransformPoint(worldPoint);
                Vector3 nrm = outwardNormal.sqrMagnitude > 0.01f ? outwardNormal.normalized : (-shotDir.normalized);
                if (nrm.sqrMagnitude < 0.01f) nrm = zone.transform.forward;
                st.WoundLocalNormal = zone.transform.InverseTransformDirection(nrm).normalized;
            }

            TacticalTelemetry.WoundAnimEvents++;

            if (kind == WoundAnimKind.FemoralLegArtery)
            {
                TacticalTelemetry.FemoralWoundEvents++;
                // Drop weapon so BOTH hands grab the bleeding thigh/femoral artery!
                if (target.Armed && target.Rifle != null && !target.Brain.PlayerControlled)
                {
                    WeaponDropPickupSystem.DropWeaponToWorld(target.Brain, target.Rifle,
                        (rag.Chest != null ? rag.Chest.transform.right : Vector3.right) * 0.9f + Vector3.up * 0.35f);
                }
                if (TacticalReflectionCache.TargetBleedingRef != null && zone != null)
                {
                    WoundBleeding wb = TacticalReflectionCache.TargetBleedingRef(target);
                    if (wb != null)
                    {
                        wb.RegisterHit(zone, worldPoint, outwardNormal.sqrMagnitude > 0.01f ? outwardNormal : -shotDir, Mathf.Clamp(energy * 30f, 24f, 60f), arterial: true, venous: true);
                    }
                }
                EmitNeckBloodBurst(target, worldPoint, outwardNormal.sqrMagnitude > 0.01f ? outwardNormal : -shotDir, shotDir, initialImpact: true, pulse: 1f, pressure: 1f);
            }
            else if (kind == WoundAnimKind.ArmShoulder && !target.Brain.PlayerControlled && target.Armed && target.Rifle != null && !target.Rifle.Pistol)
            {
                // Shot in arm/shoulder -> lose grip on heavy rifle; brave bots can draw their one-handed sidearm!
                WeaponDropPickupSystem.DropWeaponToWorld(target.Brain, target.Rifle,
                    (rag.Chest != null ? rag.Chest.transform.right : Vector3.right) * 1.0f + Vector3.up * 0.3f);
                if (st.Traits.Courage >= 0.55f && target.Brain.Sidearm != null && !target.Brain.Sidearm.Empty)
                {
                    target.Brain.SwitchWeapon(1);
                }
            }
        }

        /// <summary>
        /// Full 20-organ anatomical bullet ray trace + localized body deformation + physiological & vocal consequences!
        /// Highlights: Thoracic/Lumbar spinal cord hits cause IMMEDIATE paraplegia/collapse WITHOUT instant death;
        /// Trachea/Carotid hits cut off speech immediately into wet throat choking/wheezing;
        /// Eyes/Jaw hits trigger blind face-covering stagger; Heart/Lungs/Liver/Spleen/Kidneys/Pelvis/Femoral each react uniquely!
        /// </summary>
        public void ProcessAnatomicalHit(ArenaTarget target, HitZone zone, Vector3 worldPoint, Vector3 outwardNormal, Vector3 shotDir, float energy, bool helmetStopped)
        {
            if (target == null || target.Body == null || zone == null) return;
            if (PlayerSandboxController.IsProtectedPlayer(target)) return;

            RagdollBody rag = target.Body;
            Vector3 dir = shotDir.sqrMagnitude > 1e-6f ? shotDir.normalized : Vector3.forward;

            // Compute exact side index for bilateral limbs (0 = Left, 1 = Right)
            int side = GetLimbSide(rag, zone);

            // 1. 3D ray trace through our 20-organ + 17-bone AnatomyModel
            AnatomicalOrgan organs = AnatomicalOrgan.None;
            BoneFractureFlags bones = BoneFractureFlags.None;
            OrganHitOutcome outcome = default;
            if (!helmetStopped && ModConfig.EnableDeepAnatomy.Value)
            {
                float span = zone.Shape != null ? Mathf.Clamp(zone.Shape.bounds.size.magnitude, 0.25f, 0.70f) : 0.45f;
                Vector3 localA = zone.transform.InverseTransformPoint(worldPoint - dir * 0.03f);
                Vector3 localB = zone.transform.InverseTransformPoint(worldPoint + dir * span);
                AnatomicalRegion reg = BodyDeformationSystem.MapRegion(zone.Region);
                int sIdx = side >= 0 ? side : 0;
                organs = AnatomyModel.TraceOrgans(reg, ToSim(localA), ToSim(localB), sIdx);
                bones = AnatomyModel.TraceBones(reg, ToSim(localA), ToSim(localB), sIdx, energy);
            }

            SoldierTacticalState st = target.Brain != null ? GetState(target.Brain) : null;
            if (st != null && (organs != AnatomicalOrgan.None || bones != BoneFractureFlags.None))
            {
                outcome = st.Anatomy.ApplyOrganDamage(organs, energy, bones);
                st.LastAnatomy = st.Anatomy.GetSnapshot();
            }

            // 2. Apply localized 3D mesh deformation + cumulative through-and-through perforation + bone kink!
            bool boneBroken = outcome.BoneShatteredNow || outcome.TriggerLimbBoneKink
                || (organs & (AnatomicalOrgan.FemurOrKnee | AnatomicalOrgan.ArmShoulderBone)) != 0;
            BodyDeformationSystem.Instance?.DeformAtImpact(target, zone, worldPoint, dir, energy, isBluntArmorDent: helmetStopped, boneFractured: boneBroken);

            if (outcome.BoneShatteredNow)
            {
                TacticalTelemetry.BoneFracturesRecorded++;
                if (outcome.KneeShatteredNow) TacticalTelemetry.KneeShatterCollapses++;
                WeaponAudioManager.PlayBoneFractureSnap(worldPoint, energy);

                // Trigger native joint fracture & visual limb kink on limb HitZones!
                if (zone.Joint != null && !zone.Fractured && !zone.Lost && zone.Region != BodyRegion.Head && zone.Region != BodyRegion.Chest)
                {
                    try { target.BreakBone(zone, worldPoint, dir, Mathf.Clamp(energy * 0.45f, 0.35f, 0.75f)); }
                    catch (Exception ex) { ModDiagnostics.LogCaught("TacticalMgr.BreakBone", ex); }
                }
            }

            if (target.Brain == null) return; // Civilian handled by CivilianAgent.OnBulletHit

            if (organs != AnatomicalOrgan.None || bones != BoneFractureFlags.None)
            {
                if (organs != AnatomicalOrgan.None) TacticalTelemetry.OrganHitsRecorded++;

                // Brain instant kill -> immediately silence any mid-sentence voice!
                if (outcome.InstantFatal)
                {
                    VoiceSoundManager.Instance?.InterruptSpeaker(target.Brain.GetInstanceID());
                    if (!rag.Dead && TacticalReflectionCache.TargetDie != null)
                    {
                        try { TacticalReflectionCache.TargetDie(target, DeathCause.Brain); }
                        catch (Exception ex) { ModDiagnostics.LogCaught("TacticalMgr.DieBrain", ex); }
                    }
                    return;
                }

                // Jaw / Mouth shattered -> cut off clear speech immediately, visually drop lower jaw, emit muffled bloody groan!
                if (outcome.JawMouthHitNow)
                {
                    VoiceSoundManager.Instance?.InterruptSpeaker(target.Brain.GetInstanceID());
                    SoldierLook sl = st != null
                        ? (st.CachedLook != null ? st.CachedLook : (st.CachedLook = target.GetComponent<SoldierLook>()))
                        : target.GetComponent<SoldierLook>();
                    if (sl != null && sl.Mouth != null)
                    {
                        sl.MouthOpen = 0.032f;
                        sl.Mouth.localScale = new Vector3(0.044f, 0.022f, 0.012f);
                    }
                    VoiceSoundManager.Instance?.TryPlaySoldierVoice(target.Brain, VoiceCategory.MouthMuffledGroan);
                }

                // Trachea / Carotid throat hit -> cut off clear speech immediately, clutch throat & choke/wheeze!
                if ((organs & (AnatomicalOrgan.Trachea | AnatomicalOrgan.CarotidArtery)) != 0)
                {
                    VoiceSoundManager.Instance?.InterruptSpeaker(target.Brain.GetInstanceID());
                    TriggerNeckWound(target, zone, worldPoint, outwardNormal, dir, energy);
                    VoiceSoundManager.Instance?.TryPlaySoldierVoice(target.Brain, VoiceCategory.ThroatChoke);
                    return;
                }

                // SPINAL CORD INJURY: drops IMMEDIATELY paralyzed, does NOT die instantly!
                if (outcome.ParalyzeLegs)
                {
                    TacticalTelemetry.SpinalParalysisEvents++;
                    if (rag.Thighs != null)
                    {
                        for (int k = 0; k < rag.Thighs.Length; k++) if (rag.Thighs[k] != null) rag.Thighs[k].Strength = 0.04f;
                    }
                    if (rag.Shins != null)
                    {
                        for (int k = 0; k < rag.Shins.Length; k++) if (rag.Shins[k] != null) rag.Shins[k].Strength = 0.04f;
                    }
                    if (outcome.ParalyzeArms && rag.UpperArms != null)
                    {
                        for (int k = 0; k < rag.UpperArms.Length; k++) if (rag.UpperArms[k] != null) rag.UpperArms[k].Strength = 0.04f;
                    }

                    if (target.Phase == ActiveRagdollPhase.Walking && TacticalReflectionCache.TargetEnterPhase != null)
                    {
                        try { TacticalReflectionCache.TargetEnterPhase(target, ActiveRagdollPhase.Collapsing); }
                        catch (Exception ex) { ModDiagnostics.LogCaught("TacticalMgr.EnterCollapsingSpine", ex); }
                    }
                    if (outcome.DropWeapon && target.Armed && target.Rifle != null && !target.Brain.PlayerControlled)
                    {
                        WeaponDropPickupSystem.DropWeaponToWorld(target.Brain, target.Rifle, dir * 0.7f + Vector3.up * 0.25f);
                    }

                    int variant = UnityEngine.Random.Range(0, 3);
                    st.WoundAnim.Trigger(WoundAnimKind.SpinalParalysis, energy, -1, variant);
                    st.WoundTargetZone = zone;
                    st.WoundLocalPoint = zone.transform.InverseTransformPoint(worldPoint);
                    st.WoundLocalNormal = zone.transform.InverseTransformDirection(outwardNormal.sqrMagnitude > 0.01f ? outwardNormal.normalized : -dir).normalized;
                    TacticalTelemetry.WoundAnimEvents++;

                    if (outcome.ParalyzeBreathing)
                    {
                        VoiceSoundManager.Instance?.InterruptSpeaker(target.Brain.GetInstanceID());
                        VoiceSoundManager.Instance?.TryPlaySoldierVoice(target.Brain, VoiceCategory.ThroatChoke);
                    }
                    else
                    {
                        VoiceSoundManager.Instance?.TryPlaySoldierVoice(target.Brain, VoiceCategory.SpinalShock);
                    }
                    return;
                }

                // SHATTERED KNEE / FEMUR / TIBIA / PELVIS OR ARM BONE FRACTURE:
                // Immediate collapse (for leg/knee/pelvis), drops two-handed gun if arm broken, phased scream -> clutch -> bandage!
                if (outcome.BoneShatteredNow && !outcome.JawMouthHitNow)
                {
                    bool isLegOrPelvis = zone.IsLeg || zone.Region == BodyRegion.Pelvis || outcome.KneeShatteredNow;
                    bool isArmBone = zone.Region == BodyRegion.UpperArm || zone.Region == BodyRegion.Forearm || zone.Region == BodyRegion.Hand
                        || (bones & (BoneFractureFlags.LeftShoulderClavicle | BoneFractureFlags.RightShoulderClavicle)) != 0;

                    if (isArmBone && side >= 0 && side <= 1)
                    {
                        if (rag.UpperArms != null && side < rag.UpperArms.Length && rag.UpperArms[side] != null)
                            rag.UpperArms[side].Strength = 0.05f;
                        if (rag.Forearms != null && side < rag.Forearms.Length && rag.Forearms[side] != null)
                            rag.Forearms[side].Strength = 0.05f;

                        // Right arm broken drops ANY held weapon; Left arm broken drops heavy 2-handed rifles & draws 1H sidearm!
                        if (!target.Brain.PlayerControlled && target.Armed && target.Rifle != null && (side == 1 || !target.Rifle.Pistol))
                        {
                            WeaponDropPickupSystem.DropWeaponToWorld(target.Brain, target.Rifle, dir * 0.9f + Vector3.up * 0.35f);
                            if (side == 0 && !st.Anatomy.RightArmBroken && target.Brain.Sidearm != null && !target.Brain.Sidearm.Empty)
                            {
                                target.Brain.SwitchWeapon(1);
                            }
                        }
                    }

                    if (isLegOrPelvis)
                    {
                        if (side >= 0 && side <= 1)
                        {
                            if (rag.Thighs != null && side < rag.Thighs.Length && rag.Thighs[side] != null)
                                rag.Thighs[side].Strength = Mathf.Min(rag.Thighs[side].Strength, outcome.KneeShatteredNow ? 0.06f : 0.12f);
                            if (rag.Shins != null && side < rag.Shins.Length && rag.Shins[side] != null)
                                rag.Shins[side].Strength = Mathf.Min(rag.Shins[side].Strength, outcome.KneeShatteredNow ? 0.05f : 0.10f);
                        }
                        if (target.Phase != ActiveRagdollPhase.OnGround && target.Phase != ActiveRagdollPhase.Falling && TacticalReflectionCache.TargetEnterPhase != null)
                        {
                            try { TacticalReflectionCache.TargetEnterPhase(target, ActiveRagdollPhase.Falling); }
                            catch (Exception ex) { ModDiagnostics.LogCaught("TacticalMgr.EnterFallingBone", ex); }
                        }
                    }

                    if (isLegOrPelvis || isArmBone)
                    {
                        st.BoneFractureZone = zone;
                        st.BoneFractureLocalPoint = zone.transform.InverseTransformPoint(worldPoint);
                        st.PoseArbiter.NotifyBoneShattered(Time.time, side >= 0 ? side : 0, isLegOrPelvis);
                        VoiceSoundManager.Instance?.TryPlaySoldierVoice(target.Brain, VoiceCategory.BoneShatterScream);
                        if ((organs & AnatomicalOrgan.FemoralArtery) == 0)
                        {
                            return;
                        }
                    }
                }

                // Trigger organ-specific multi-variation wound animation!
                WoundAnimKind organAnim = WoundAnimationModel.ClassifyFromOrgans(organs, helmetStopped);
                if (organAnim != WoundAnimKind.None)
                {
                    int variant = (st.InstanceId + (int)organs) % 3;
                    st.WoundAnim.Trigger(organAnim, energy, side, variant);
                    st.WoundTargetZone = zone;
                    st.WoundLocalPoint = zone.transform.InverseTransformPoint(worldPoint);
                    st.WoundLocalNormal = zone.transform.InverseTransformDirection(outwardNormal.sqrMagnitude > 0.01f ? outwardNormal.normalized : -dir).normalized;
                    TacticalTelemetry.WoundAnimEvents++;

                    if (outcome.DropWeapon && target.Armed && target.Rifle != null && !target.Brain.PlayerControlled)
                    {
                        WeaponDropPickupSystem.DropWeaponToWorld(target.Brain, target.Rifle, dir * 0.9f + Vector3.up * 0.35f);
                    }
                    if (outcome.ImmediateCollapse && target.Phase == ActiveRagdollPhase.Walking && TacticalReflectionCache.TargetEnterPhase != null)
                    {
                        try { TacticalReflectionCache.TargetEnterPhase(target, ActiveRagdollPhase.Collapsing); }
                        catch (Exception ex) { ModDiagnostics.LogCaught("TacticalMgr.EnterCollapsingOrgan", ex); }
                    }

                    if (organAnim == WoundAnimKind.FemoralLegArtery)
                    {
                        TacticalTelemetry.FemoralWoundEvents++;
                        EmitNeckBloodBurst(target, worldPoint, outwardNormal.sqrMagnitude > 0.01f ? outwardNormal : -dir, dir, initialImpact: true, pulse: 1f, pressure: 1f);
                        VoiceSoundManager.Instance?.TryPlaySoldierVoice(target.Brain, VoiceCategory.WoundAgonyGroan);
                    }
                    else if ((organs & (AnatomicalOrgan.LeftLung | AnatomicalOrgan.RightLung | AnatomicalOrgan.Diaphragm)) != 0)
                    {
                        VoiceSoundManager.Instance?.TryPlaySoldierVoice(target.Brain, VoiceCategory.LungWheezeCough);
                    }
                    else if ((organs & (AnatomicalOrgan.StomachGut | AnatomicalOrgan.Liver | AnatomicalOrgan.Spleen | AnatomicalOrgan.Kidneys | AnatomicalOrgan.PelvisBone)) != 0)
                    {
                        VoiceSoundManager.Instance?.TryPlaySoldierVoice(target.Brain, UnityEngine.Random.value < 0.55f ? VoiceCategory.WoundAgonyGroan : VoiceCategory.PainHit);
                    }
                    else
                    {
                        VoiceSoundManager.Instance?.TryPlaySoldierVoice(target.Brain, VoiceCategory.PainHit);
                    }
                    return;
                }
            }

            // Fallback to existing region-based wound animation + pain vocalization
            TriggerWoundAnimation(target, zone, worldPoint, outwardNormal, dir, energy, helmetStopped);
            if (!helmetStopped)
            {
                VoiceSoundManager.Instance?.TryPlaySoldierVoice(target.Brain, VoiceCategory.PainHit);
            }
        }

        private void StepAllWoundsAndPosesFixed(float dt)
        {
            var all = CombatBrain.All;
            int count = all.Count;
            if (count == 0)
            {
                ActiveBrokenArmCount = 0;
                return;
            }

            float now = Time.time;
            bool detailedWounds = ModConfig.EnableDetailedWoundAnimations.Value;
            int brokenArmCnt = 0;

            for (int i = 0; i < count; i++)
            {
                CombatBrain b = all[i];
                if (b == null || b.Body == null || b.Body.Body == null) continue;
                int id = b.GetInstanceID();
                if (!states.TryGetValue(id, out SoldierTacticalState st)) continue;

                ArenaTarget target = b.Body;
                RagdollBody rag = target.Body;
                bool bodyDead = rag.Dead;
                bool deadForPose = !b.Alive || bodyDead;

                bool healthyFastPath = !deadForPose && !b.PlayerControlled && b.Captive == CombatBrain.Captivity.None
                    && b.Current != CombatBrain.Mode.Aid && b.DraggedBy == null
                    && target.Phase == ActiveRagdollPhase.Walking && !target.KneelingHeld && !target.Prone
                    && b.Severity < 0.05f && !st.NeckWound.Active && !st.WoundAnim.Active
                    && !st.Anatomy.AnyKneeShattered && !st.Anatomy.LeftArmBroken && !st.Anatomy.RightArmBroken
                    && !st.Anatomy.LegsParalyzed && !st.Anatomy.ArmsParalyzed
                    && !st.EnemyApproachingClose && !st.EnemyAimingAtMe
                    && st.LastPose.WinningState == ExclusivePoseState.None
                    && !st.LastPose.LeftArmForceLimp && !st.LastPose.RightArmForceLimp
                    && !st.PoseArbiter.IsBoneAgonyActive(now)
                    && (target.Vitals == null || target.Vitals.Consciousness >= 0.24f);

                if (healthyFastPath)
                {
                    if (detailedWounds && st.LastWoundAnim.Active) st.LastWoundAnim = default;
                    continue;
                }

                StepPoseArbiterAndBoneShieldForSoldier(b, st, id, target, rag, deadForPose, now);
                if (st.LastPose.LeftArmForceLimp || st.LastPose.RightArmForceLimp)
                {
                    brokenArmCnt++;
                }

                bool hasNeck = st.NeckWound.Active;
                bool hasWound = detailedWounds && st.WoundAnim.Active;
                if (!hasNeck && !hasWound)
                {
                    if (detailedWounds) st.LastWoundAnim = default;
                    continue;
                }

                float heartPhase = target.Vitals != null ? target.Vitals.HeartPhase : (now * 1.8f);
                float pressure = target.Vitals != null ? target.Vitals.Pressure : 0.75f;
                float consciousness = target.Vitals != null ? target.Vitals.Consciousness : 0.85f;

                if (hasNeck)
                {
                    StepNeckWoundForSoldier(b, st, target, rag, bodyDead, dt, now, heartPhase, pressure, consciousness);
                }
                if (hasWound && !st.NeckWound.Active)
                {
                    StepWoundAnimationForSoldier(b, st, target, rag, bodyDead, dt, now, heartPhase, pressure, consciousness);
                }
                else if (detailedWounds && !st.WoundAnim.Active)
                {
                    st.LastWoundAnim = default;
                }
            }

            ActiveBrokenArmCount = brokenArmCnt;
        }

        private void StepPoseArbiterAndBoneShieldForSoldier(CombatBrain b, SoldierTacticalState st, int id, ArenaTarget target, RagdollBody rag, bool dead, float now)
        {
            bool unconscious = target.Vitals != null && target.Vitals.Consciousness < 0.24f;
            bool onGround = target.Phase == ActiveRagdollPhase.OnGround || target.Phase == ActiveRagdollPhase.Falling || target.Phase == ActiveRagdollPhase.Collapsing;
            bool kneelingOrCrippled = target.KneelingHeld || target.Prone || st.Anatomy.LeftLegOrKneeBroken || st.Anatomy.RightLegOrKneeBroken;
            bool selfAid = b.Current == CombatBrain.Mode.Aid;
            // NOTE: CombatBrain.Captured sets Orders.Dragged=true on downed captives even when nobody is dragging them!
            // Always check b.DraggedBy != null for true physical CASEVAC dragging!
            bool dragged = b.DraggedBy != null;
            bool captive = b.Captive != CombatBrain.Captivity.None;

            var poseOut = st.PoseArbiter.Evaluate(now, new PoseArbiterInput
            {
                IsDead = dead,
                IsUnconscious = unconscious,
                IsBeingDragged = dragged,
                IsSurrenderedOrCaptive = captive,
                IsPerformingSelfAid = selfAid,
                IsOnGround = onGround,
                IsKneelingOrCrippled = kneelingOrCrippled,
                InjurySeverity = b.Severity,
                LegsParalyzed = st.Anatomy.LegsParalyzed,
                ArmsParalyzed = st.Anatomy.ArmsParalyzed,
                LeftArmBroken = st.Anatomy.LeftArmBroken || (rag.UpperArms != null && rag.UpperArms.Length > 0 && rag.UpperArms[0] != null && (rag.UpperArms[0].Fractured || rag.UpperArms[0].Lost)),
                RightArmBroken = st.Anatomy.RightArmBroken || (rag.UpperArms != null && rag.UpperArms.Length > 1 && rag.UpperArms[1] != null && (rag.UpperArms[1].Fractured || rag.UpperArms[1].Lost)),
                LeftLegBroken = st.Anatomy.LeftLegOrKneeBroken || (rag.Thighs != null && rag.Thighs.Length > 0 && rag.Thighs[0] != null && rag.Thighs[0].Fractured),
                RightLegBroken = st.Anatomy.RightLegOrKneeBroken || (rag.Thighs != null && rag.Thighs.Length > 1 && rag.Thighs[1] != null && rag.Thighs[1].Fractured),
                NeckWoundActive = st.NeckWound.Active && st.LastNeck.ClutchingNeck,
                ActiveWoundKind = st.WoundAnim.Active ? st.WoundAnim.ActiveKind : WoundAnimKind.None,
                ActiveWoundAgeSec = st.WoundAnim.AgeSec,
                ActiveBoneAgony = st.PoseArbiter.IsBoneAgonyActive(now),
                BoneAgonyAgeSec = st.PoseArbiter.BoneAgonyAge(now),
                BoneAgonyLimbSide = st.PoseArbiter.BoneFractureSide,
                ActiveHitReactionMove = now < st.HitReactionUntil && st.HasHitReactionGoal,
                EnemyApproachingClose = st.EnemyApproachingClose,
                EnemyAimingDirectlyAtMe = st.EnemyAimingAtMe,
                NearestEnemyDist = st.NearestThreatDist,
                HoldingFirearmReadyToShootBack = target.Armed && target.Rifle != null && !target.Rifle.Empty && !captive,
                Archetype = st.Traits.Archetype
            });
            st.LastPose = poseOut;

            if (dead || b.PlayerControlled) return;

            // 1. Keep broken / paralyzed arms genuinely limp so they NEVER raise in surrender, cower, or clutching!
            if (poseOut.LeftArmForceLimp)
            {
                if (rag.UpperArms != null && rag.UpperArms.Length > 0 && rag.UpperArms[0] != null)
                    rag.UpperArms[0].Strength = Mathf.Min(rag.UpperArms[0].Strength, 0.05f);
                if (rag.Forearms != null && rag.Forearms.Length > 0 && rag.Forearms[0] != null)
                    rag.Forearms[0].Strength = Mathf.Min(rag.Forearms[0].Strength, 0.05f);
            }
            if (poseOut.RightArmForceLimp)
            {
                if (rag.UpperArms != null && rag.UpperArms.Length > 1 && rag.UpperArms[1] != null)
                    rag.UpperArms[1].Strength = Mathf.Min(rag.UpperArms[1].Strength, 0.05f);
                if (rag.Forearms != null && rag.Forearms.Length > 1 && rag.Forearms[1] != null)
                    rag.Forearms[1].Strength = Mathf.Min(rag.Forearms[1].Strength, 0.05f);
            }
            if (st.Anatomy.AnyKneeShattered)
            {
                bool lk = (st.Anatomy.Fractures & BoneFractureFlags.LeftKneeJoint) != 0;
                bool rk = (st.Anatomy.Fractures & BoneFractureFlags.RightKneeJoint) != 0;
                float kneeCap = st.PoseArbiter.IsBoneAgonyActive(now) ? 0.08f : 0.36f;
                if (lk && rag.Shins != null && rag.Shins.Length > 0 && rag.Shins[0] != null)
                    rag.Shins[0].Strength = Mathf.Min(rag.Shins[0].Strength, kneeCap);
                if (rk && rag.Shins != null && rag.Shins.Length > 1 && rag.Shins[1] != null)
                    rag.Shins[1].Strength = Mathf.Min(rag.Shins[1].Strength, kneeCap);
            }

            // 2. Cancel conflicting Self-Aid immediately when a higher-priority emergency/threat wins!
            if (poseOut.CancelActiveSelfAid && selfAid && TacticalReflectionCache.BrainEndAid != null)
            {
                try { TacticalReflectionCache.BrainEndAid(b); }
                catch (Exception ex) { ModDiagnostics.LogCaught("TacticalMgr.CancelSelfAid", ex); }
            }

            if (poseOut.RequestBoneScreamVoice)
            {
                VoiceSoundManager.Instance?.TryPlaySoldierVoice(b, VoiceCategory.BoneShatterScream);
            }
            if (poseOut.RequestCowerPleadVoice)
            {
                VoiceSoundManager.Instance?.TryPlaySoldierVoice(b, VoiceCategory.DefensiveCowerPlead);
            }

            // 3. Execute exclusive physical pose for BoneFractureAgony OR DefensiveHandShield!
            bool isCower = poseOut.WinningState == ExclusivePoseState.DefensiveHandShield;
            if (isCower && !st.WasDefensiveShielding)
            {
                TacticalTelemetry.DefensiveHandShieldEvents++;
            }
            st.WasDefensiveShielding = isCower;

            if (st.Lod.Tier > PhysicsLodTier.MidReduced) return;

            if (poseOut.WinningState == ExclusivePoseState.BoneFractureAgony && poseOut.BonePhase == BoneAgonyPhase.CollapseAndScream)
            {
                HitZone bz = st.BoneFractureZone != null ? st.BoneFractureZone : rag.Pelvis;
                if (bz != null && bz.Body != null && rag.Hands != null && rag.Hands.Length >= 2)
                {
                    Vector3 boneWorld = bz.transform.TransformPoint(st.BoneFractureLocalPoint);
                    float tremor = Mathf.Sin(now * 26f) * 0.018f;
                    float w = poseOut.BlendWeight01;
                    for (int s = 0; s < 2; s++)
                    {
                        bool canUse = (s == 0) ? poseOut.UseLeftArm : poseOut.UseRightArm;
                        if (!canUse) continue;
                        // If an arm itself was broken, only the OTHER healthy arm clutches the broken arm!
                        if (!st.PoseArbiter.BoneFractureIsLeg && st.PoseArbiter.BoneFractureSide == s) continue;

                        HitZone hand = rag.Hands[s];
                        if (hand == null || hand.Body == null || hand.Body.isKinematic || hand.Lost) continue;
                        float sgn = s == 0 ? -1f : 1f;
                        Vector3 desired = boneWorld + bz.transform.right * (sgn * 0.045f) + Vector3.up * (0.03f + tremor);
                        Vector3 err = desired - hand.Body.position;
                        Vector3 relVel = hand.Body.velocity - bz.Body.velocity;
                        hand.Body.AddForce(Vector3.ClampMagnitude(err * 120f - relVel * 12f, 36f) * w, ForceMode.Acceleration);
                    }
                }
            }
            else if (isCower)
            {
                // Activate native analytical 2-bone IK DriveCower when OnGround (natively checks ArmsWork(0) & ArmsWork(1)!)
                // Clear vanilla Captured Orders.Dragged flag when not actually dragged so ArenaTarget.DriveGround runs DriveCower!
                if (!dragged && target.Orders.Dragged)
                {
                    CombatOrders co = target.Orders;
                    co.Dragged = false;
                    co.StayDown = true;
                    target.Orders = co;
                }
                target.FearFrom = st.ThreatAimSourceWorld;
                target.FearUntil = now + 0.65f;

                // If kneeling / sitting / standing-crippled (not yet OnGround), shield face & chest with intact arm(s)!
                if (poseOut.ApplyKneelingHandShield && rag.Head != null && rag.Head.Body != null && rag.Hands != null && rag.Hands.Length >= 2)
                {
                    Vector3 headPos = rag.Head.Body.position;
                    Vector3 toThreat = st.ThreatAimSourceWorld - headPos;
                    if (toThreat.sqrMagnitude < 0.01f) toThreat = rag.Head.transform.forward;
                    toThreat.Normalize();
                    Vector3 right = Vector3.Cross(Vector3.up, toThreat).normalized;
                    if (right.sqrMagnitude < 0.01f) right = rag.Head.transform.right;

                    float tremor = Mathf.Sin(now * 21f + id) * 0.012f;
                    float w = poseOut.BlendWeight01;
                    for (int s = 0; s < 2; s++)
                    {
                        bool canUse = (s == 0) ? poseOut.UseLeftArm : poseOut.UseRightArm;
                        if (!canUse) continue; // Broken arm hangs limp — NEVER shields!

                        HitZone hand = rag.Hands[s];
                        if (hand == null || hand.Body == null || hand.Body.isKinematic || hand.Lost) continue;
                        float sgn = s == 0 ? -1f : 1f;
                        // Raise palms & forearms in front of face/forehead toward aiming enemy!
                        Vector3 shieldGoal = headPos + toThreat * 0.16f + right * (sgn * 0.075f) + Vector3.up * (s == 0 ? 0.05f : -0.02f) + Vector3.up * tremor;
                        Vector3 err = shieldGoal - hand.Body.position;
                        Vector3 relVel = hand.Body.velocity - rag.Head.Body.velocity;
                        hand.Body.AddForce(Vector3.ClampMagnitude(err * 115f - relVel * 11f, 34f) * w, ForceMode.Acceleration);
                    }

                    // Flinch head slightly away from gun barrel
                    rag.Head.Body.AddTorque(Vector3.up * (((id & 1) == 0 ? 1f : -1f) * 1.4f * w), ForceMode.Acceleration);
                }
            }
        }

        private void StepWoundAnimationForSoldier(CombatBrain b, SoldierTacticalState st, ArenaTarget target, RagdollBody rag, bool dead, float dt, float now, float heartPhase, float pressure, float consciousness)
        {
            var snap = st.WoundAnim.Step(dt, heartPhase, pressure, consciousness, dead);
            st.LastWoundAnim = snap;
            if (!snap.Active) return;

            if (!dead && snap.ExtraBleedMlPerSec > 0f && target.Vitals != null && !PlayerSandboxController.IsProtectedPlayer(target))
            {
                target.Vitals.Bleed(snap.ExtraBleedMlPerSec * dt);
            }

            // LOD guard: skip expensive per-hand PD forces for distant bots (> 48m)
            if (st.Lod.Tier > PhysicsLodTier.MidReduced) return;

            HitZone wz = st.WoundTargetZone;
            if (wz == null)
            {
                if (snap.Kind == WoundAnimKind.FemoralLegArtery || snap.Kind == WoundAnimKind.LegLimpStumble)
                    wz = (rag.Thighs != null && rag.Thighs.Length >= 2) ? rag.Thighs[snap.TargetSide == 0 ? 0 : 1] : rag.Pelvis;
                else if (snap.Kind == WoundAnimKind.AbdomenGut)
                    wz = rag.Pelvis;
                else if (snap.Kind == WoundAnimKind.HelmetConcussion)
                    wz = rag.Head;
                else
                    wz = rag.Chest;
            }
            if (wz == null || wz.Body == null) return;

            Vector3 woundWorld = wz.transform.TransformPoint(st.WoundLocalPoint);
            Vector3 woundNormal = wz.transform.TransformDirection(st.WoundLocalNormal).normalized;
            if (woundNormal.sqrMagnitude < 0.01f) woundNormal = wz.transform.forward;

            // Apply physical hand-clutching / spinal paralysis / blind stagger forces ONLY when PoseArbiter grants exclusive ownership!
            bool ownsPose = st.LastPose.WinningState == ExclusivePoseState.SevereOrganClutch
                || st.LastPose.WinningState == ExclusivePoseState.SpinalParalysisSprawl;
            float blendW = Mathf.Max(0.25f, st.LastPose.BlendWeight01);
            if (!dead && !b.PlayerControlled && ownsPose && rag.Hands != null && rag.Hands.Length >= 2)
            {
                if (snap.ParalyzedLegsSprawl)
                {
                    if (rag.Thighs != null)
                    {
                        for (int k = 0; k < rag.Thighs.Length; k++) if (rag.Thighs[k] != null && rag.Thighs[k].Strength > 0.05f) rag.Thighs[k].Strength = 0.04f;
                    }
                    if (rag.Shins != null)
                    {
                        for (int k = 0; k < rag.Shins.Length; k++) if (rag.Shins[k] != null && rag.Shins[k].Strength > 0.05f) rag.Shins[k].Strength = 0.04f;
                    }
                    if ((st.LastPose.UseLeftArm || st.LastPose.UseRightArm) && rag.Chest != null && rag.Chest.Body != null)
                    {
                        if (snap.Variant == 0)
                        {
                            rag.Chest.Body.AddForce(Vector3.up * 6.5f, ForceMode.Acceleration);
                        }
                        else if (snap.Variant == 2 && snap.AgeSec > 1.2f)
                        {
                            Vector3 crawlDir = -rag.Chest.transform.forward; crawlDir.y = 0f;
                            if (crawlDir.sqrMagnitude > 0.01f)
                                rag.Chest.Body.AddForce(crawlDir.normalized * 5.2f + Vector3.up * 2.5f, ForceMode.Acceleration);
                        }
                    }
                }
                else if (snap.ClutchWithBothHands)
                {
                    Vector3 sideAxis = wz.transform.right;
                    float spread = snap.Kind == WoundAnimKind.HelmetConcussion ? 0.145f
                        : (snap.Kind == WoundAnimKind.EyesFaceBlind ? 0.068f : 0.055f);
                    for (int s = 0; s < 2; s++)
                    {
                        bool armIntact = (s == 0) ? st.LastPose.UseLeftArm : st.LastPose.UseRightArm;
                        if (!armIntact) continue; // Broken arm NEVER clutches!

                        HitZone hand = rag.Hands[s];
                        if (hand == null || hand.Body == null || hand.Body.isKinematic || hand.Lost) continue;
                        float sgn = s == 0 ? -1f : 1f;
                        Vector3 desired;
                        if (snap.Kind == WoundAnimKind.HelmetConcussion && rag.Head != null && rag.Head.Body != null)
                            desired = rag.Head.Body.position + rag.Head.transform.right * (sgn * spread) + rag.Head.transform.up * 0.03f;
                        else if (snap.Kind == WoundAnimKind.EyesFaceBlind && rag.Head != null && rag.Head.Body != null)
                            desired = rag.Head.Body.position + rag.Head.transform.forward * 0.095f + rag.Head.transform.right * (sgn * spread) + rag.Head.transform.up * 0.01f;
                        else
                            desired = woundWorld + sideAxis * (sgn * spread) + woundNormal * 0.04f;
                        Vector3 err = desired - hand.Body.position;
                        Vector3 relVel = hand.Body.velocity - wz.Body.velocity;
                        hand.Body.AddForce(Vector3.ClampMagnitude(err * 135f - relVel * 12f, 40f) * blendW, ForceMode.Acceleration);
                    }
                }
                else if (snap.ClutchWithOffHand)
                {
                    int handIdx = (snap.Kind == WoundAnimKind.ArmShoulder && snap.TargetSide == 0) ? 1 : 0;
                    bool armIntact = handIdx == 0 ? st.LastPose.UseLeftArm : st.LastPose.UseRightArm;
                    if (!armIntact)
                    {
                        handIdx = 1 - handIdx;
                        armIntact = handIdx == 0 ? st.LastPose.UseLeftArm : st.LastPose.UseRightArm;
                    }
                    if (armIntact)
                    {
                        HitZone hand = rag.Hands[handIdx];
                        if (hand != null && hand.Body != null && !hand.Body.isKinematic && !hand.Lost)
                        {
                            Vector3 desired = woundWorld + woundNormal * 0.045f;
                            Vector3 err = desired - hand.Body.position;
                            Vector3 relVel = hand.Body.velocity - wz.Body.velocity;
                            hand.Body.AddForce(Vector3.ClampMagnitude(err * 110f - relVel * 11f, 34f) * blendW, ForceMode.Acceleration);
                        }
                    }
                }

                if (snap.ForceProne && !target.Prone && target.Phase == ActiveRagdollPhase.Walking)
                {
                    target.HoldKneel(false, default(Vector3));
                    target.GoProne();
                }
                else if (snap.ForceKneelOrSit && target.Phase == ActiveRagdollPhase.Walking && !target.KneelingHeld && !target.Prone)
                {
                    target.HoldKneel(true, woundWorld, ArenaTarget.KneelWork.SelfPress, -1);
                }
            }

            // Periodic organic vocalizations for sustained severe wounds (throttled cleanly by VoiceDirectorModel!)
            if (!dead && consciousness >= 0.25f && now >= st.NextWoundVoiceAt)
            {
                st.NextWoundVoiceAt = now + UnityEngine.Random.Range(4.8f, 8.2f);
                if (snap.Kind == WoundAnimKind.SpinalParalysis)
                {
                    VoiceCategory vc = st.Anatomy.BreathingParalyzed
                        ? VoiceCategory.ThroatChoke
                        : (UnityEngine.Random.value < 0.55f ? VoiceCategory.SpinalShock : VoiceCategory.MedicHelpCall);
                    VoiceSoundManager.Instance?.TryPlaySoldierVoice(b, vc);
                }
                else if (snap.Kind == WoundAnimKind.ChestLung)
                {
                    VoiceSoundManager.Instance?.TryPlaySoldierVoice(b, VoiceCategory.LungWheezeCough);
                }
                else if (snap.Kind == WoundAnimKind.FemoralLegArtery || snap.Kind == WoundAnimKind.AbdomenGut || snap.Kind == WoundAnimKind.PelvisCollapse || snap.Kind == WoundAnimKind.KidneyBackSpasm)
                {
                    VoiceSoundManager.Instance?.TryPlaySoldierVoice(b, UnityEngine.Random.value < 0.5f ? VoiceCategory.MedicHelpCall : VoiceCategory.WoundAgonyGroan);
                }
            }

            // Femoral leg artery pulsing bright-crimson blood spurt & drips!
            if (snap.Kind == WoundAnimKind.FemoralLegArtery)
            {
                if (snap.PulseIntensity01 > 0.24f && now >= st.WoundNextSprayAt)
                {
                    st.WoundNextSprayAt = now + 0.065f;
                    EmitNeckBloodBurst(target, woundWorld, woundNormal, woundNormal, initialImpact: false,
                        pulse: snap.PulseIntensity01, pressure: snap.Pressure01);
                }
                if (snap.Pressure01 > 0.08f && now >= st.WoundNextDripAt)
                {
                    st.WoundNextDripAt = now + (dead ? 0.26f : 0.12f);
                    EmitNeckBloodDrip(target, woundWorld, woundNormal, snap.Pressure01);
                }
            }
            else if ((snap.Kind == WoundAnimKind.ChestLung || snap.Kind == WoundAnimKind.AbdomenGut)
                && !dead && snap.Pressure01 > 0.15f && now >= st.WoundNextDripAt)
            {
                st.WoundNextDripAt = now + 0.28f;
                EmitNeckBloodDrip(target, woundWorld, woundNormal, snap.Pressure01 * 0.65f);
            }
        }

        // =========================================================================
        //  TACTICAL HIT REACTIONS & SMART ANTI-OPEN-FIELD BANDAGING
        // =========================================================================
        public void TriggerHitReaction(CombatBrain b, ArenaTarget target, HitZone zone, float energy, Vector3 shotDir)
        {
            if (!ModConfig.EnableHitReactionsAndSmartBandage.Value) return;
            if (b == null || !b.Alive || b.PlayerControlled || b.Captive != CombatBrain.Captivity.None) return;

            SoldierTacticalState st = GetState(b);
            Vector3 pos = SafePos(b);
            CoverPoint cp = GetVanillaCover(b);
            bool inCover = cp != null && (cp.Position - pos).sqrMagnitude < 2.6f * 2.6f;

            int nearbyAllies = 0;
            SoldierGrid.QueryRadius(pos.x, pos.z, 22f, queryScratch);
            for (int i = 0; i < queryScratch.Count; i++)
            {
                CombatBrain o = queryScratch[i];
                if (o != null && o != b && o.Alive && o.Team == b.Team && o.Captive == CombatBrain.Captivity.None)
                    nearbyAllies++;
            }

            bool isArterial = st.NeckWound.Active || st.WoundAnim.ActiveKind == WoundAnimKind.FemoralLegArtery;
            bool isLeg = zone != null && (zone.Region == BodyRegion.Thigh || zone.Region == BodyRegion.Shin || zone.Region == BodyRegion.Foot);
            bool isArm = zone != null && (zone.Region == BodyRegion.UpperArm || zone.Region == BodyRegion.Forearm || zone.Region == BodyRegion.Hand);
            bool isTorso = zone != null && (zone.Region == BodyRegion.Chest || zone.Region == BodyRegion.Pelvis);

            var react = BotPersonalityModel.EvaluateHitReaction(in st.Traits, new HitReactionInput
            {
                InjurySeverity = b.Severity,
                HitEnergy = energy,
                IsArterialOrNeck = isArterial,
                IsLegHit = isLeg,
                IsArmHit = isArm,
                IsGutOrChestHit = isTorso,
                InCover = inCover,
                UnderFire = b.Suppression > 0.12f || Time.time - target.LastAttackTime < 4.0f,
                EnemyVisible = b.EnemyVisible,
                NearestEnemyDist = b.Enemy != null ? Vector3.Distance(pos, SafePos(b.Enemy)) : 45f,
                NearbyAllies = nearbyAllies,
                Morale = st.Morale.Morale,
                Suppression = Mathf.Max(b.Suppression, st.LastSuppression.Level),
                WitnessedPowExecution = st.Memory.WitnessedPowExecution,
                Rng01 = UnityEngine.Random.value
            });

            st.ActiveHitReaction = react.Kind;
            st.HitReactionUntil = Time.time + react.DurationSec;
            st.CurrentEmotion = react.Emotion;
            st.HasHitReactionGoal = false;
            TacticalTelemetry.HitReactionEvents++;

            if (react.Kind == HitReactionKind.DesperateSurrender && ModConfig.EnablePrisonerOverhaul.Value
                && !st.Memory.NeverSurrender && !st.IsRallySteeled && MatchElapsedSeconds >= 18f && nearbyAllies == 0)
            {
                b.Surrender();
                return;
            }

            if (react.DropWeapon && target.Armed && target.Rifle != null && !target.Rifle.Pistol)
            {
                WeaponDropPickupSystem.DropWeaponToWorld(b, target.Rifle, shotDir.normalized * 1.2f + Vector3.up * 0.4f);
            }

            if (react.Kind == HitReactionKind.SprintToCover || react.Kind == HitReactionKind.DiveProneAndCrawl || react.Kind == HitReactionKind.PanicFlee)
            {
                // Find nearest cover point or escape vector away from incoming bullet!
                Vector3 threatPos = b.Enemy != null ? SafePos(b.Enemy) : (pos - shotDir.normalized * 25f);
                CoverPoint bestCover = FindNearestSafeCover(b, pos, threatPos, 28f);
                if (bestCover != null)
                {
                    st.HitReactionGoal = bestCover.Position;
                    st.HasHitReactionGoal = true;
                }
                else
                {
                    Vector3 away = pos - threatPos; away.y = 0f;
                    if (away.sqrMagnitude < 0.01f) away = -b.transform.forward;
                    away.Normalize();
                    Vector3 lateral = Vector3.Cross(Vector3.up, away) * (((st.InstanceId & 1) == 0) ? 0.55f : -0.55f);
                    Vector3 escapeProbe = pos + (away + lateral).normalized * 12f;
                    if (NavMesh.SamplePosition(escapeProbe, out NavMeshHit hit, 6f, -1))
                    {
                        st.HitReactionGoal = hit.position;
                        st.HasHitReactionGoal = true;
                    }
                }

                if (react.Kind == HitReactionKind.DiveProneAndCrawl && target.Phase == ActiveRagdollPhase.Walking && target.ProneRoom())
                {
                    target.GoProne();
                }
            }

            if (react.ShoutReaction && UnityEngine.Random.value < 0.24f)
            {
                BattleDirector.Report($"{b.name} [{BotPersonalityModel.ArchetypeNameRu(st.Traits.Archetype)}] {react.ReactionRu}", b.Team);
            }
        }

        private CoverPoint FindNearestSafeCover(CombatBrain b, Vector3 pos, Vector3 threatPos, float radius)
        {
            CoverGrid.QueryRadius(pos.x, pos.z, radius, coverScratch);
            CoverPoint best = null;
            float bestScore = float.MaxValue;
            Vector3 toThreat = threatPos - pos; toThreat.y = 0f;
            if (toThreat.sqrMagnitude > 0.01f) toThreat.Normalize();

            for (int i = 0; i < coverScratch.Count; i++)
            {
                CoverPoint c = coverScratch[i];
                if (c == null) continue;
                if (c.Occupant != null && c.Occupant != b) continue;
                Vector3 d = c.Position - pos; d.y = 0f;
                float dist = d.magnitude;
                if (dist > radius || dist < 0.8f) continue;
                float towardThreat = dist > 0.1f ? Vector3.Dot(d / dist, toThreat) : 0f;
                float score = dist + Mathf.Max(0f, towardThreat) * 14f - (c.Protects(threatPos) ? 9f : 0f);
                if (score < bestScore)
                {
                    bestScore = score;
                    best = c;
                }
            }
            return best;
        }

        // =========================================================================
        //  FAKE SURRENDER / PERFIDY (Cunning bots can trick captors & pull a gun!)
        // =========================================================================
        public void EvaluatePerfidyOnSurrender(CombatBrain b)
        {
            if (!ModConfig.EnableFakeSurrenderPerfidy.Value || b == null || b.PlayerControlled) return;
            SoldierTacticalState st = GetState(b);
            if (st == null || st.Perfidy != PerfidyState.None || st.CompletelyDisarmed) return;

            bool hasConcealed = (b.Sidearm != null && !b.Sidearm.Empty) || b.Grenades > 0;
            bool looseNear = WeaponDropPickupSystem.FindNearestLooseWeapon(SafePos(b), 5.0f) != null;

            bool willFake = PrisonerModel.ShouldPlanFakeSurrender(new PerfidyPlanInput
            {
                Traits = st.Traits,
                WitnessedPowExecution = st.Memory.WitnessedPowExecution,
                HasConcealedSidearmOrGrenade = hasConcealed,
                NearbyDroppedWeapon = looseNear,
                InjurySeverity = b.Severity,
                Rng01 = UnityEngine.Random.value
            });

            if (willFake)
            {
                st.Perfidy = PerfidyState.FakingSurrender;
                st.FakeSurrenderStartedAt = Time.time;
                st.CurrentEmotion = BotEmotion.DeceptiveCalm;
                TacticalTelemetry.FakeSurrendersPlanned++;
            }
        }

        private void StepPerfidyCheck(CombatBrain b, SoldierTacticalState st, Vector3 pos)
        {
            if (!ModConfig.EnableFakeSurrenderPerfidy.Value) return;
            if (st.Perfidy != PerfidyState.FakingSurrender) return;

            CombatBrain captor = st.PlayerCaptor != null ? st.PlayerCaptor : b.Captor;
            bool captorAlive = captor != null && captor.Alive;
            float captorDist = captorAlive ? Vector3.Distance(pos, SafePos(captor)) : 999f;

            float aimAwayDeg = 180f;
            bool captorBusy = false;
            if (captorAlive)
            {
                Vector3 capPos = SafePos(captor);
                Vector3 capFwd = (captor.Body != null && captor.Body.Body != null && captor.Body.Body.Head != null)
                    ? captor.Body.Body.Head.transform.forward : captor.transform.forward;
                capFwd.y = 0f;
                Vector3 toPow = pos - capPos; toPow.y = 0f;
                if (capFwd.sqrMagnitude > 0.01f && toPow.sqrMagnitude > 0.01f)
                    aimAwayDeg = Vector3.Angle(capFwd, toPow);
                captorBusy = captor.Reloading || captor.Current == CombatBrain.Mode.Aid || captor.Current == CombatBrain.Mode.Treat;
            }

            int otherCaptorAllies = 0;
            int captorTeam = captorAlive ? captor.Team : (1 - b.Team);
            SoldierGrid.QueryRadius(pos.x, pos.z, 13f, queryScratch);
            for (int k = 0; k < queryScratch.Count; k++)
            {
                CombatBrain o = queryScratch[k];
                if (o != null && o != captor && o.Alive && o.Team == captorTeam && o.Body != null && o.Body.Armed)
                    otherCaptorAllies++;
            }

            bool hasConcealed = !st.CompletelyDisarmed && ((b.Sidearm != null && !b.Sidearm.Empty) || b.Grenades > 0);
            CarriedRifle looseGun = WeaponDropPickupSystem.FindNearestLooseWeapon(pos, 5.2f);

            bool trigger = PrisonerModel.ShouldTriggerFakeSurrenderAmbush(new PerfidyAmbushInput
            {
                FakeDurationSec = Time.time - st.FakeSurrenderStartedAt,
                CaptorDist = captorDist,
                CaptorAimAngleAwayDeg = aimAwayDeg,
                CaptorReloadingOrBandaging = captorBusy,
                CaptorAlive = captorAlive,
                OtherArmedCaptorAlliesWithin12m = otherCaptorAllies,
                HasConcealedWeapon = hasConcealed,
                DroppedWeaponWithin5m = looseGun != null,
                CompletelyDisarmed = st.CompletelyDisarmed
            });

            if (trigger)
            {
                ExecuteFakeSurrenderAmbush(b, st, captor, looseGun);
            }
        }

        public void ExecuteFakeSurrenderAmbush(CombatBrain b, SoldierTacticalState st, CombatBrain captor, CarriedRifle looseGun)
        {
            if (b == null || !b.Alive || st == null) return;

            st.Perfidy = PerfidyState.AmbushTriggered;
            st.CurrentEmotion = BotEmotion.Rage;
            st.PowCommand = PrisonerCommand.None;
            st.PlayerCaptor = null;
            st.WasCaptiveBeforeDeath = false; // Legitimate combatant again — shooting them is NOT a POW execution!
            if (ActivePowMenuTarget == b) ClosePowMenu();

            if (b.Captor != null && b.Captor.EscortOf == b) b.Captor.EscortOf = null;
            b.Captor = null;
            b.Captive = CombatBrain.Captivity.None;
            b.CaptivityDecided = false;

            if (b.Body != null)
            {
                if (b.Body.KneelingHeld) b.Body.HoldKneel(false, default(Vector3));
                if (b.Body.Vitals != null) b.Body.Vitals.Stress(1.0f);
            }
            st.Morale.Reset(75f);

            string method = "схватился за оружие";
            if (!st.CompletelyDisarmed && b.Sidearm != null && !b.Sidearm.Empty)
            {
                if (b.Sidearm.Stowed) b.Sidearm.Unstow();
                if (!b.Sidearm.Held) b.Sidearm.Restore(true);
                b.Body.Rifle = b.Sidearm;
                method = $"выхватил скрытый {b.Sidearm.Def?.Name ?? "пистолет"}!";
            }
            else if (!st.CompletelyDisarmed && b.Grenades > 0 && captor != null && TacticalReflectionCache.BrainThrowGrenade != null)
            {
                try { TacticalReflectionCache.BrainThrowGrenade(b, SafePos(captor)); }
                catch (Exception ex) { ModDiagnostics.LogCaught("TacticalMgr.PerfidyGrenade", ex); }
                method = "выхватил спрятанную гранату!";
            }
            else if (looseGun != null)
            {
                st.AmbushScrambleWeapon = looseGun;
                if (Vector3.Distance(SafePos(b), looseGun.transform.position) < 2.2f)
                {
                    WeaponDropPickupSystem.PickupWorldWeapon(b, looseGun);
                    st.AmbushScrambleWeapon = null;
                }
                method = $"бросился за лежащим {looseGun.Def?.Name ?? "оружием"}!";
            }

            if (captor != null && captor.Alive)
            {
                b.Reveal(captor);
            }

            TacticalTelemetry.FakeSurrenderAmbushes++;
            VoiceSoundManager.Instance?.TryPlaySoldierVoice(b, VoiceCategory.PerfidyAmbush);
            string alert = $"ЛОЖНАЯ СДАЧА! {b.name} обманул и {method}";
            BattleDirector.Report(alert, b.Team);
            BattleDirector.Instance?.Notice?.Invoke(alert);
        }

        // =========================================================================
        //  NECK WOUND SYSTEM: TWO-HANDED THROAT GRABBING + PULSING ARTERIAL BLOOD
        // =========================================================================
        public void TriggerNeckWound(ArenaTarget target, HitZone zone, Vector3 worldPoint, Vector3 outwardNormal, Vector3 shotDir, float energy)
        {
            if (target == null || target.Brain == null || target.Body == null || target.Body.Chest == null) return;
            if (PlayerSandboxController.IsProtectedPlayer(target)) return;

            SoldierTacticalState st = GetState(target.Brain);
            bool alreadyActive = st.NeckWound.Active;
            st.NeckWound.Inflict(energy);

            Transform chestTf = target.Body.Chest.transform;
            Vector3 localPt = chestTf.InverseTransformPoint(worldPoint);
            // Clamp cleanly onto the throat/neck collar area so hands & blood align naturally on the neck
            localPt.x = Mathf.Clamp(localPt.x, -0.07f, 0.07f);
            localPt.y = Mathf.Clamp(localPt.y, 0.18f, 0.255f);
            localPt.z = Mathf.Clamp(localPt.z, -0.055f, 0.075f);
            st.NeckLocalPoint = localPt;

            Vector3 nrm = outwardNormal.sqrMagnitude > 0.01f ? outwardNormal.normalized : (-shotDir.normalized);
            if (nrm.sqrMagnitude < 0.01f) nrm = chestTf.forward;
            st.NeckLocalNormal = chestTf.InverseTransformDirection(nrm).normalized;

            // Drop weapon immediately so BOTH hands are free to desperately clutch the neck!
            if (target.Armed && target.Rifle != null)
            {
                WeaponDropPickupSystem.DropWeaponToWorld(target.Brain, target.Rifle, chestTf.right * 1.1f + Vector3.up * 0.45f, autoSwitchNext: false);
            }

            // Register heavy arterial wound on Chest/Neck for native decals & bleeding pool
            if (TacticalReflectionCache.TargetBleedingRef != null)
            {
                WoundBleeding wb = TacticalReflectionCache.TargetBleedingRef(target);
                if (wb != null)
                {
                    wb.RegisterHit(target.Body.Chest, chestTf.TransformPoint(localPt), nrm, Mathf.Clamp(energy * 32f, 22f, 65f), arterial: true, venous: true);
                }
            }

            // Immediate vivid arterial blood burst & fine mist puff
            EmitNeckBloodBurst(target, chestTf.TransformPoint(localPt), nrm, shotDir, initialImpact: true, pulse: 1f, pressure: 1f);

            if (!alreadyActive)
            {
                TacticalTelemetry.NeckWoundEvents++;
                st.Morale.OnWounded(0.85f);
                st.Suppression.AddCombatShock(0.75f);
            }
        }

        private void StepNeckWoundForSoldier(CombatBrain b, SoldierTacticalState st, ArenaTarget target, RagdollBody rag, bool dead, float dt, float now, float heartPhase, float pressure, float consciousness)
        {
            if (rag.Chest == null || rag.Chest.Body == null) return;

            st.LastNeck = st.NeckWound.Step(dt, heartPhase, pressure, consciousness, dead);

            // Stop tracking post-mortem once pressure completely drops out
            if (dead && st.LastNeck.AgeSec > 10f)
            {
                st.NeckWound.Reset();
                return;
            }

            // Drain carotid blood loss into physiology
            if (!dead && target.Vitals != null && !PlayerSandboxController.IsProtectedPlayer(target))
            {
                target.Vitals.Bleed(st.LastNeck.BleedMlPerSec * dt);
            }

            Transform chestTf = rag.Chest.transform;
            Vector3 neckWorld = chestTf.TransformPoint(st.NeckLocalPoint);
            Vector3 neckNormal = chestTf.TransformDirection(st.NeckLocalNormal).normalized;
            if (neckNormal.sqrMagnitude < 0.01f) neckNormal = chestTf.forward;
            Vector3 chestRight = chestTf.right;

            // Physical throat clutching ONLY with intact, non-broken arms under exclusive NeckArteryClutch state!
            if (st.LastNeck.ClutchingNeck && !b.PlayerControlled && st.LastPose.WinningState == ExclusivePoseState.NeckArteryClutch)
            {
                if (target.Armed && target.Rifle != null)
                {
                    WeaponDropPickupSystem.DropWeaponToWorld(b, target.Rifle, chestRight * 0.9f + Vector3.up * 0.3f, autoSwitchNext: false);
                }

                if (rag.Hands != null && rag.Hands.Length >= 2)
                {
                    for (int side = 0; side < 2; side++)
                    {
                        bool armIntact = side == 0 ? st.LastPose.UseLeftArm : st.LastPose.UseRightArm;
                        if (!armIntact) continue;

                        HitZone hand = rag.Hands[side];
                        if (hand == null || hand.Body == null || hand.Body.isKinematic || hand.Lost) continue;
                        float sgn = side == 0 ? -1f : 1f;
                        Vector3 desired = neckWorld + chestRight * (sgn * 0.052f) + neckNormal * 0.042f - chestTf.up * 0.015f;
                        Vector3 err = desired - hand.Body.position;
                        Vector3 relVel = hand.Body.velocity - rag.Chest.Body.velocity;
                        Vector3 force = Vector3.ClampMagnitude(err * 155f - relVel * 14f, 45f);
                        hand.Body.AddForce(force, ForceMode.Acceleration);
                    }
                }

                if (rag.Forearms != null && rag.Forearms.Length >= 2)
                {
                    for (int side = 0; side < 2; side++)
                    {
                        bool armIntact = side == 0 ? st.LastPose.UseLeftArm : st.LastPose.UseRightArm;
                        if (!armIntact) continue;

                        HitZone fa = rag.Forearms[side];
                        if (fa == null || fa.Body == null || fa.Body.isKinematic || fa.Lost) continue;
                        float sgn = side == 0 ? -1f : 1f;
                        Vector3 desiredElbow = neckWorld + chestRight * (sgn * 0.16f) + neckNormal * 0.12f - chestTf.up * 0.14f;
                        Vector3 err = desiredElbow - fa.Body.position;
                        Vector3 relVel = fa.Body.velocity - rag.Chest.Body.velocity;
                        fa.Body.AddForce(Vector3.ClampMagnitude(err * 55f - relVel * 8f, 22f), ForceMode.Acceleration);
                    }
                }

                if (st.LastNeck.CollapsedToKnees && target.Phase == ActiveRagdollPhase.Walking && !target.KneelingHeld)
                {
                    target.HoldKneel(true, neckWorld, ArenaTarget.KneelWork.SelfPress, -1);
                }

                // Periodic ragged throat choking / wheezing / gasping while clutching neck!
                if (now >= st.NextWoundVoiceAt)
                {
                    st.NextWoundVoiceAt = now + UnityEngine.Random.Range(3.6f, 5.8f);
                    VoiceSoundManager.Instance?.TryPlaySoldierVoice(b, VoiceCategory.ThroatChoke);
                }
            }

            // Pulsing systolic arterial blood spray through fingers + continuous dripping down chest!
            if (st.LastNeck.PulseIntensity01 > 0.22f && now >= st.NeckNextSprayAt)
            {
                st.NeckNextSprayAt = now + 0.055f;
                EmitNeckBloodBurst(target, neckWorld, neckNormal, neckNormal, initialImpact: false,
                    pulse: st.LastNeck.PulseIntensity01, pressure: st.LastNeck.Pressure01);
            }
            if (st.LastNeck.Pressure01 > 0.08f && now >= st.NeckNextDripAt)
            {
                st.NeckNextDripAt = now + (dead ? 0.24f : 0.11f);
                EmitNeckBloodDrip(target, neckWorld, neckNormal, st.LastNeck.Pressure01);
            }
        }

        private static void EmitNeckBloodBurst(ArenaTarget target, Vector3 origin, Vector3 normal, Vector3 dir, bool initialImpact, float pulse, float pressure)
        {
            if (DummyWarMod.TestLab.TestLabConfig.IsHeadless || Application.isBatchMode) return;
            ReconstructionDemo demo = ReconstructionDemo.Instance;
            if (demo == null || demo.Droplets == null) return;

            int srcId = target.Body != null ? target.Body.GetInstanceID() : target.GetInstanceID();
            Vector3 bodyVel = (target.Body != null && target.Body.Chest != null && target.Body.Chest.Body != null)
                ? Vector3.ClampMagnitude(target.Body.Chest.Body.velocity, 6f)
                : Vector3.zero;

            Optimization.OptimizationPatches.BypassDropletThrottle = true;
            try
            {
                Vector3 baseDir = (normal + Vector3.up * 0.22f).normalized;
                int drops = initialImpact ? 14 : Mathf.Clamp(Mathf.RoundToInt(2 + pulse * 4f), 2, 6);
                for (int i = 0; i < drops; i++)
                {
                    Vector3 spread = UnityEngine.Random.insideUnitSphere * (initialImpact ? 0.45f : 0.28f);
                    Vector3 jetDir = (baseDir + spread).normalized;
                    float spd = (initialImpact ? UnityEngine.Random.Range(1.8f, 4.0f) : UnityEngine.Random.Range(0.95f, 2.95f) * (0.45f + pulse * 0.85f)) * Mathf.Sqrt(Mathf.Max(0.12f, pressure));
                    float vol = initialImpact ? UnityEngine.Random.Range(0.18f, 0.48f) : UnityEngine.Random.Range(0.24f, 0.56f);
                    float diam = Mathf.Pow(6f * vol * 1e-6f / 3.14159265f, 1f / 3f) * UnityEngine.Random.Range(1.1f, 1.55f);
                    // sat = 0.98f produces vivid oxygenated bright-crimson arterial blood!
                    demo.Droplets.Emit(origin + normal * 0.015f, bodyVel + jetDir * spd, diam, vol, DropKind.Spray, srcId, 4.5f, 0f, 0.98f, 0, -1);
                }

                // Fine arterial mist puff on impact & strong heartbeats
                if (initialImpact || pulse > 0.65f)
                {
                    demo.Droplets.Emit(origin + normal * 0.03f, bodyVel + baseDir * 0.9f + UnityEngine.Random.insideUnitSphere * 0.25f,
                        initialImpact ? 0.14f : 0.08f, 0f, DropKind.Puff, srcId, 0.45f, 0f, 0.98f, 0, -1);
                }
            }
            finally
            {
                Optimization.OptimizationPatches.BypassDropletThrottle = false;
            }
        }

        private static void EmitNeckBloodDrip(ArenaTarget target, Vector3 origin, Vector3 normal, float pressure)
        {
            if (DummyWarMod.TestLab.TestLabConfig.IsHeadless || Application.isBatchMode) return;
            ReconstructionDemo demo = ReconstructionDemo.Instance;
            if (demo == null || demo.Droplets == null) return;

            int srcId = target.Body != null ? target.Body.GetInstanceID() : target.GetInstanceID();
            Vector3 bodyVel = (target.Body != null && target.Body.Chest != null && target.Body.Chest.Body != null)
                ? Vector3.ClampMagnitude(target.Body.Chest.Body.velocity, 5f)
                : Vector3.zero;

            Optimization.OptimizationPatches.BypassDropletThrottle = true;
            try
            {
                for (int i = 0; i < 2; i++)
                {
                    Vector3 offset = normal * 0.025f + UnityEngine.Random.insideUnitSphere * 0.03f;
                    Vector3 vel = bodyVel + normal * UnityEngine.Random.Range(0.15f, 0.55f) * pressure + Vector3.down * UnityEngine.Random.Range(0.15f, 0.45f);
                    float vol = UnityEngine.Random.Range(0.30f, 0.65f);
                    float diam = Mathf.Pow(6f * vol * 1e-6f / 3.14159265f, 1f / 3f) * 1.25f;
                    demo.Droplets.Emit(origin + offset, vel, diam, vol, DropKind.Drip, srcId, 4.5f, 0f, 0.94f, 0, -1);
                }
            }
            finally
            {
                Optimization.OptimizationPatches.BypassDropletThrottle = false;
            }
        }

        // =========================================================================
        //  POW EXECUTION WITNESS MEMORY (Saw captive killed -> NEVER surrenders!)
        // =========================================================================
        public void NotifyPowExecuted(CombatBrain victim, Vector3 deathPos)
        {
            if (victim == null) return;
            int victimTeam = Mathf.Clamp(victim.Team, 0, 1);

            SoldierGrid.QueryRadius(deathPos.x, deathPos.z, 55f, helperQueryScratch);
            int witnessedCount = 0;
            string firstWitnessName = null;

            for (int i = 0; i < helperQueryScratch.Count; i++)
            {
                CombatBrain ally = helperQueryScratch[i];
                if (ally == null || ally == victim || !ally.Alive || ally.Team != victimTeam || ally.PlayerControlled)
                    continue;

                Vector3 allyPos = SafePos(ally);
                float dist = Vector3.Distance(allyPos, deathPos);
                if (dist > 55f) continue;

                // Direct line of sight up to 55m, OR audible gunfire/screams of prisoner execution within 20m
                bool directSight = !Physics.Linecast(allyPos + Vector3.up * 1.45f, deathPos + Vector3.up * 1.0f, ~((1 << 8) | (1 << 2)), QueryTriggerInteraction.Ignore);
                if (!directSight && dist > 20f) continue;

                SoldierTacticalState ast = GetState(ally);
                bool wasAlreadyWitness = ast.Memory.WitnessedPowExecution;
                ast.Memory.RecordPowExecutionWitnessed(directSight, Time.time);
                ast.Morale.OnObjectiveCaptured(); // Rage overrides paralysis — turns into fierce resolve!

                if (!wasAlreadyWitness)
                {
                    witnessedCount++;
                    TacticalTelemetry.PowExecutionsWitnessed++;
                    if (firstWitnessName == null)
                    {
                        firstWitnessName = ally.name;
                        VoiceSoundManager.Instance?.TryPlaySoldierVoice(ally, VoiceCategory.WitnessExecutionRage);
                    }
                }
            }

            if (witnessedCount > 0)
            {
                string msg = witnessedCount == 1
                    ? $"{firstWitnessName} видел убийство пленного — больше НЕ СДАСТСЯ! (Сражается до конца)"
                    : $"{witnessedCount} бойцов видели убийство пленного — отряд больше НЕ СДАЁТСЯ!";
                BattleDirector.Report(msg, victimTeam);
                BattleDirector.Instance?.Notice?.Invoke(msg);
            }
        }

        public void NotifyEnemyMercy(int prisonerTeam, Vector3 releasePos)
        {
            SoldierGrid.QueryRadius(releasePos.x, releasePos.z, 42f, helperQueryScratch);
            for (int i = 0; i < helperQueryScratch.Count; i++)
            {
                CombatBrain ally = helperQueryScratch[i];
                if (ally == null || !ally.Alive || ally.Team != prisonerTeam) continue;
                GetState(ally).Memory.RecordEnemyMercy();
            }
        }

        // =========================================================================
        //  FRIENDLY TEAMMATE / COMMISSAR REACTION TO SURRENDERING ALLY
        // =========================================================================
        public void HandleAllyWitnessedSurrender(CombatBrain deserter)
        {
            if (!ModConfig.EnableFriendlyDeserterResponse.Value) return;
            if (deserter == null || !deserter.Alive || deserter.PlayerControlled) return;

            int team = Mathf.Clamp(deserter.Team, 0, 1);
            SoldierTacticalState deserterSt = GetState(deserter);
            if (deserterSt == null) return;

            // Count alive active squadmates on this team
            int squadAlive = 0;
            var all = CombatBrain.All;
            for (int i = 0; i < all.Count; i++)
            {
                CombatBrain c = all[i];
                if (c != null && c.Alive && c.Team == team && c.Captive == CombatBrain.Captivity.None)
                    squadAlive++;
            }

            Vector3 deserterPos = SafePos(deserter);
            Vector3 deserterChest = (deserter.Body != null && deserter.Body.Body != null && deserter.Body.Body.Chest != null && deserter.Body.Body.Chest.Body != null)
                ? deserter.Body.Body.Chest.Body.position
                : (deserterPos + Vector3.up * 0.95f);

            SoldierGrid.QueryRadius(deserterPos.x, deserterPos.z, 24f, deserterScanScratch);
            bool execAssigned = false;
            bool shoutTriggered = false;
            float now = Time.time;

            for (int i = 0; i < deserterScanScratch.Count; i++)
            {
                CombatBrain ally = deserterScanScratch[i];
                if (ally == null || ally == deserter || !ally.Alive || ally.Team != team || ally.PlayerControlled)
                    continue;
                if (ally.Captive != CombatBrain.Captivity.None || ally.Body == null)
                    continue;
                if (ally.Body.Phase != ActiveRagdollPhase.Walking)
                    continue;

                Vector3 allyPos = SafePos(ally);
                float dist = Vector3.Distance(allyPos, deserterPos);
                if (dist > 24f || dist < 0.6f) continue;

                Vector3 allyEye = (ally.Body.Body != null && ally.Body.Body.Head != null && ally.Body.Body.Head.Body != null)
                    ? ally.Body.Body.Head.Body.position
                    : (allyPos + Vector3.up * 1.45f);
                if (!HasClearThreatLineOfSight(allyEye, deserterChest))
                    continue;

                SoldierTacticalState ast = GetState(ally);
                if (ast == null) continue;
                bool armedWithAmmo = ally.Body.Armed && ally.Body.Rifle != null && !ally.Body.Rifle.Empty && !ally.Body.Rifle.Launcher;

                var dec = PrisonerModel.EvaluateAllySurrenderReaction(new AllySurrenderReactionInput
                {
                    WitnessTraits = ast.Traits,
                    WitnessIsCommander = ally.Duty == CombatBrain.Role.Commander,
                    WitnessWitnessedPowExecution = ast.Memory.WitnessedPowExecution,
                    WitnessArmedWithAmmo = armedWithAmmo && !ast.Anatomy.RightArmBroken && !ast.Anatomy.ArmsParalyzed,
                    WitnessHasLineOfSight = true,
                    WitnessIsPlayerControlled = ally.PlayerControlled,
                    DistanceMeters = dist,
                    SquadAliveCount = squadAlive,
                    TimeSinceTeamDeserterExecSec = now - lastTeamDeserterExecAt[team],
                    Rng01 = UnityEngine.Random.value
                });

                if (dec.Kind == AllySurrenderReactionKind.ExecuteDeserter && !execAssigned)
                {
                    execAssigned = true;
                    lastTeamDeserterExecAt[team] = now;
                    ast.DeserterExecutionTarget = deserter;
                    ast.DeserterExecUntil = now + 5.5f;
                    ast.CurrentEmotion = BotEmotion.Rage;
                    deserterSt.TargetedByFriendlyCommissar = true;
                    VoiceSoundManager.Instance?.TryPlaySoldierVoice(ally, VoiceCategory.WitnessExecutionRage);
                    BattleDirector.Report($"{ally.name} в ярости открывает огонь по дезертиру {deserter.name}!", team);
                }
                else if (dec.Kind == AllySurrenderReactionKind.ShoutStop && !shoutTriggered)
                {
                    shoutTriggered = true;
                    VoiceSoundManager.Instance?.TryPlaySoldierVoice(ally, VoiceCategory.CommanderNoSurrender);
                    if (dec.BoostNearbyResolve)
                    {
                        for (int k = 0; k < deserterScanScratch.Count; k++)
                        {
                            CombatBrain mate = deserterScanScratch[k];
                            if (mate == null || mate == deserter || !mate.Alive || mate.Team != team || mate.Captive != CombatBrain.Captivity.None)
                                continue;
                            SoldierTacticalState mst = GetState(mate);
                            if (mst == null) continue;
                            mst.CommanderRallyUntil = Mathf.Max(mst.CommanderRallyUntil, now + 12f);
                            if (mst.Morale.Morale < 65f) mst.Morale.OnObjectiveCaptured();
                        }
                    }
                }

                if (execAssigned && shoutTriggered) break;
            }
        }

        public void OnFriendlyDeserterShot(CombatBrain victim, Vector3 pos)
        {
            if (victim == null) return;
            SoldierTacticalState vst = GetState(victim);
            if (vst != null)
            {
                if (vst.FriendlyDeserterShotRecorded) return;
                vst.FriendlyDeserterShotRecorded = true;
            }

            TacticalTelemetry.FriendlyDesertersShot++;
            int team = Mathf.Clamp(victim.Team, 0, 1);
            float now = Time.time;

            // Clear any commissar still locked onto this dead deserter
            var all = CombatBrain.All;
            for (int i = 0; i < all.Count; i++)
            {
                CombatBrain b = all[i];
                if (b == null || b.Team != team) continue;
                int id = b.GetInstanceID();
                if (states.TryGetValue(id, out SoldierTacticalState bst) && bst.DeserterExecutionTarget == victim)
                {
                    bst.DeserterExecutionTarget = null;
                    bst.DeserterExecUntil = -100f;
                }
            }

            // Apply commissar deterrence to hardened soldiers & morale shock to sensitive/cowardly soldiers
            SoldierGrid.QueryRadius(pos.x, pos.z, 30f, deserterScanScratch);
            for (int i = 0; i < deserterScanScratch.Count; i++)
            {
                CombatBrain ally = deserterScanScratch[i];
                if (ally == null || ally == victim || !ally.Alive || ally.Team != team || ally.PlayerControlled || ally.Captive != CombatBrain.Captivity.None)
                    continue;

                Vector3 allyPos = SafePos(ally);
                float dist = Vector3.Distance(allyPos, pos);
                if (dist > 30f) continue;
                bool directSight = HasClearThreatLineOfSight(allyPos + Vector3.up * 1.45f, pos + Vector3.up * 0.9f);
                if (!directSight && dist > 18f) continue;

                SoldierTacticalState ast = GetState(ally);
                if (ast == null) continue;
                BotArchetype arch = ast.Traits.Archetype;
                if (arch == BotArchetype.Disciplined || arch == BotArchetype.Stoic || arch == BotArchetype.Aggressive)
                {
                    ast.CommissarDeterrenceUntil = Mathf.Max(ast.CommissarDeterrenceUntil, now + 30f);
                }
                else if (arch == BotArchetype.Coward || arch == BotArchetype.Rookie)
                {
                    ast.Morale.OnSurrenderDemand(14f / 16f); // Exact -14 morale shock!
                    ast.CurrentEmotion = BotEmotion.Shock;
                }
                else if (arch == BotArchetype.MedicHeart)
                {
                    ast.Morale.OnSurrenderDemand(10f / 16f); // Exact -10 morale shock!
                    ast.CurrentEmotion = BotEmotion.Shock;
                }
            }

            BattleDirector.Report($"{victim.name} расстрелян своими за попытку сдачи!", team);
        }

        private void LiberatePrisoner(CombatBrain b, SoldierTacticalState st, Vector3 pos, PrisonerLiberationDecision dec, CarriedRifle nearLoose)
        {
            if (b == null || !b.Alive || st == null) return;

            if (b.Captor != null && b.Captor.EscortOf == b) b.Captor.EscortOf = null;
            if (st.OriginalCaptor != null && st.OriginalCaptor.EscortOf == b) st.OriginalCaptor.EscortOf = null;

            b.Captor = null;
            b.Captive = CombatBrain.Captivity.None;
            b.CaptivityDecided = false;

            st.PowCommand = PrisonerCommand.None;
            st.PlayerCaptor = null;
            st.OriginalCaptor = null;
            st.CaptorWasAlive = false;
            st.CaptorNeutralizedAt = -100f;
            st.UnguardedSeconds = 0f;
            st.TargetedByFriendlyCommissar = false;
            st.WasCaptiveBeforeDeath = false;
            if (st.Perfidy == PerfidyState.FakingSurrender) st.Perfidy = PerfidyState.None;
            if (ActivePowMenuTarget == b) ClosePowMenu();

            if (b.Body != null)
            {
                if (b.Body.KneelingHeld) b.Body.HoldKneel(false, default(Vector3));
                if (b.Body.Vitals != null) b.Body.Vitals.Stress(0.75f);
            }
            if (TacticalReflectionCache.BrainPanicUntilRef != null)
            {
                TacticalReflectionCache.BrainPanicUntilRef(b) = 0f;
            }
            st.NextSurrenderCheck = Time.time + 6.0f;
            st.Morale.Reset(dec.RestoredMorale);
            st.CurrentEmotion = BotEmotion.Adrenaline;

            // Rearm immediately: concealed weapon first, otherwise scramble for nearest dropped weapon within 10.5m!
            if (b.Body != null && !b.Body.Armed)
            {
                if (!st.CompletelyDisarmed && b.Sidearm != null && !b.Sidearm.Empty)
                {
                    if (b.Sidearm.Stowed) b.Sidearm.Unstow();
                    if (!b.Sidearm.Held) b.Sidearm.Restore(true);
                    b.Body.Rifle = b.Sidearm;
                }
                else
                {
                    CarriedRifle gun = nearLoose != null ? nearLoose : WeaponDropPickupSystem.FindNearestLooseWeapon(pos, 10.5f);
                    if (gun != null && !gun.Held && !gun.Stowed)
                    {
                        if (Vector3.Distance(pos, gun.transform.position) < 2.2f)
                        {
                            WeaponDropPickupSystem.PickupWorldWeapon(b, gun);
                            st.AmbushScrambleWeapon = null;
                        }
                        else
                        {
                            st.AmbushScrambleWeapon = gun;
                        }
                    }
                }
            }

            TacticalTelemetry.PrisonersLiberated++;
            if (dec.ShoutCombatCry)
            {
                BotArchetype eff = st.Memory.WitnessedPowExecution ? BotArchetype.Vengeful : st.Traits.Archetype;
                VoiceCategory cry = (eff == BotArchetype.Fanatic || eff == BotArchetype.Vengeful)
                    ? VoiceCategory.WitnessExecutionRage
                    : VoiceCategory.CommanderFlankAttack;
                VoiceSoundManager.Instance?.TryPlaySoldierVoice(b, cry);
            }
            BattleDirector.Report($"{b.name} освободился и возвращается в бой!", Mathf.Clamp(b.Team, 0, 1));
        }

        private bool TryComputeWithdrawGoal(CombatBrain b, Vector3 pos, Vector3 threatPos, out Vector3 goal)
        {
            goal = pos;
            Vector3 away = pos - threatPos; away.y = 0f;
            if (away.sqrMagnitude < 0.01f)
            {
                Vector3 home = b.HasHome ? b.HomeBase : (BattleDirector.Instance != null ? BattleDirector.Instance.BasePoint(Mathf.Clamp(b.Team, 0, 1)) : pos - b.transform.forward * 12f);
                away = home - pos; away.y = 0f;
            }
            if (away.sqrMagnitude < 0.01f) away = -b.transform.forward;
            away.Normalize();

            // 1. Prefer unoccupied rear cover that moves away from threat and protects from threatPos
            CoverGrid.QueryRadius(pos.x, pos.z, 26f, coverScratch);
            CoverPoint bestCover = null;
            float bestScore = float.MaxValue;
            float curThreatDist = FlatDist(pos, threatPos);
            for (int i = 0; i < coverScratch.Count; i++)
            {
                CoverPoint c = coverScratch[i];
                if (c == null || (c.Occupant != null && c.Occupant != b)) continue;
                Vector3 dVec = c.Position - pos; dVec.y = 0f;
                float dist = dVec.magnitude;
                if (dist < 2.2f || dist > 26f) continue;
                float newThreatDist = FlatDist(c.Position, threatPos);
                if (newThreatDist < curThreatDist + 1.5f) continue; // Must actually withdraw rearward!
                float alignAway = Vector3.Dot(dVec / dist, away);
                float score = dist - alignAway * 7f - (c.Protects(threatPos) ? 10f : 0f);
                if (score < bestScore)
                {
                    bestScore = score;
                    bestCover = c;
                }
            }
            if (bestCover != null)
            {
                goal = bestCover.Position;
                return true;
            }

            // 2. Fall back toward nearest alive armed ally who is farther from threat
            float bestAllyDist = float.MaxValue;
            Vector3 allyFallback = Vector3.zero;
            bool foundAlly = false;
            SoldierGrid.QueryRadius(pos.x, pos.z, 30f, helperQueryScratch);
            for (int i = 0; i < helperQueryScratch.Count; i++)
            {
                CombatBrain o = helperQueryScratch[i];
                if (o == null || o == b || !o.Alive || o.Team != b.Team || o.Captive != CombatBrain.Captivity.None) continue;
                if (o.Body == null || !o.Body.Armed) continue;
                Vector3 oPos = SafePos(o);
                if (FlatDist(oPos, threatPos) <= curThreatDist + 2.5f) continue;
                float d = FlatDist(pos, oPos);
                if (d > 3.5f && d < bestAllyDist)
                {
                    bestAllyDist = d;
                    allyFallback = oPos;
                    foundAlly = true;
                }
            }
            if (foundAlly && NavMesh.SamplePosition(allyFallback, out NavMeshHit allyHit, 4f, -1))
            {
                goal = allyHit.position;
                return true;
            }

            // 3. Controlled NavMesh fallback point blended toward friendly home base
            Vector3 homeBias = b.HasHome ? b.HomeBase : (BattleDirector.Instance != null ? BattleDirector.Instance.BasePoint(Mathf.Clamp(b.Team, 0, 1)) : pos + away * 12f);
            Vector3 toHome = homeBias - pos; toHome.y = 0f;
            Vector3 retreatDir = toHome.sqrMagnitude > 4f ? (away * 0.65f + toHome.normalized * 0.35f).normalized : away;
            Vector3 probe = pos + retreatDir * 11f;
            if (NavMesh.SamplePosition(probe, out NavMeshHit navHit, 5.5f, -1))
            {
                goal = navHit.position;
                return true;
            }
            return false;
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
                return;
            }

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
                    RecordKillzone(t, pos, b.Duty == CombatBrain.Role.Commander ? 2.0f : 1.0f);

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
                        for (int k = 0; k < helperQueryScratch.Count; k++)
                        {
                            CombatBrain ally = helperQueryScratch[k];
                            if (ally != null && ally != b && ally.Alive && ally.Team == t)
                            {
                                float d = Vector3.Distance(pos, SafePos(ally));
                                SoldierTacticalState ast = GetState(ally);
                                ast.Morale.OnAllyKilledNearby(d, wasCmd);
                                ast.Memory.RecordAllyDeath();
                            }
                        }
                    }
                    continue;
                }

                if (!b.Alive) continue;
                st.WasCaptiveBeforeDeath = b.Captive != CombatBrain.Captivity.None && st.Perfidy != PerfidyState.AmbushTriggered;
                st.Memory.Step(dt);
                st.Anatomy.Step(dt);
                st.LastAnatomy = st.Anatomy.GetSnapshot();

                // Fake surrender / perfidy check + weapon scramble for ambushing bots
                if (b.Captive != CombatBrain.Captivity.None)
                {
                    StepPerfidyCheck(b, st, pos);
                }
                else if (st.AmbushScrambleWeapon != null && b.Body != null && !b.Body.Armed)
                {
                    if (st.AmbushScrambleWeapon.Held || st.AmbushScrambleWeapon.Stowed)
                    {
                        st.AmbushScrambleWeapon = null;
                    }
                    else if (Vector3.Distance(pos, st.AmbushScrambleWeapon.transform.position) < 2.2f)
                    {
                        WeaponDropPickupSystem.PickupWorldWeapon(b, st.AmbushScrambleWeapon);
                        st.AmbushScrambleWeapon = null;
                    }
                }
                else if (!b.PlayerControlled && b.Body != null && !b.Body.Armed && !st.NeckWound.Active && st.WoundAnim.ActiveKind != WoundAnimKind.FemoralLegArtery)
                {
                    // Unarmed living bot opportunistically grabs a nearby dropped gun!
                    CarriedRifle nearGun = WeaponDropPickupSystem.FindNearestLooseWeapon(pos, 4.5f);
                    if (nearGun != null)
                    {
                        if (Vector3.Distance(pos, nearGun.transform.position) < 1.9f)
                            WeaponDropPickupSystem.PickupWorldWeapon(b, nearGun);
                        else
                            st.AmbushScrambleWeapon = nearGun;
                    }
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
                if (!b.PlayerControlled && b.Body != null)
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

                // Check Player camera/rifle aim first so wounded bots cower & shield face when the player aims at or walks up to them!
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
                        if (los)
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
                        if (sqr < 34f * 34f) nearbyEnemies++;
                        if (sqr < 30f * 30f) enemies30++;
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
                            if ((d < 7.8f || aimedByAi) && HasClearThreatLineOfSight(oEye, myChestPos))
                            {
                                if (d < nearestThreat) { nearestThreat = d; threatAimSrc = oEye; }
                                if (d <= 7.8f) enemyClose = true;
                                if (aimedByAi) enemyAiming = true;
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
                    if (st.LastMedical.HasArterialBleed && !st.LastMedical.TourniquetApplied && b.Body.Vitals.BloodLost < st.LastMedical.BloodLostMl)
                    {
                        b.Body.Vitals.Bleed(Mathf.Min(18f * dt, st.LastMedical.BloodLostMl - b.Body.Vitals.BloodLost));
                    }
                }

                // 2. Suppression sync & step
                if (supOn)
                {
                    st.Suppression.SyncExternalLevel(b.Suppression);
                    st.LastSuppression = st.Suppression.Step(dt, inCover, cmdNear, st.Morale.Morale * 0.01f);
                    if (st.LastSuppression.Level > b.Suppression)
                    {
                        SetVanillaSuppression(b, st.LastSuppression.Level);
                    }
                    bool isPinned = st.LastSuppression.Posture == SuppressionPosture.PinnedProne;
                    if (isPinned && !st.WasPinned) TacticalTelemetry.SuppressionPinEvents++;
                    st.WasPinned = isPinned;
                }

                // 3. Morale step
                if (morOn && !b.PlayerControlled && b.Captive == CombatBrain.Captivity.None)
                {
                    bool isFlanked = false;
                    if (b.Enemy != null && b.Body != null && b.Body.Body != null && b.Body.Body.Chest != null)
                    {
                        Vector3 fwd = b.Body.Body.Chest.transform.forward; fwd.y = 0f;
                        Vector3 toEnemy = SafePos(b.Enemy) - pos; toEnemy.y = 0f;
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
                    float nearestEnemyDist = b.Enemy != null ? Vector3.Distance(pos, SafePos(b.Enemy)) : (enemies30 > 0 ? 18f : 999f);
                    bool enemyWeak = b.Enemy != null && (b.Enemy.Suppression > 0.55f || b.Enemy.Reloading || b.Enemy.Severity > 0.4f);
                    var sit = new SituationInput
                    {
                        Morale = st.LastMorale.Morale,
                        Suppression = supOn ? st.LastSuppression.Level : b.Suppression,
                        InjurySeverity = sev,
                        NearbyAllies = nearbyAllies,
                        NearbyEnemies = nearbyEnemies,
                        NearestEnemyDist = nearestEnemyDist,
                        HasCover = inCover,
                        HasGrenades = b.Grenades > 0,
                        OutOfAmmo = outOfAmmo,
                        Unarmed = b.Body == null || !b.Body.Armed,
                        EnemySuppressedOrReloading = enemyWeak,
                        InCloseQuarters = nearestEnemyDist < 20f
                    };
                    st.LastDecision = BotPersonalityModel.EvaluateSituation(in st.Traits, st.Memory, in sit);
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
                            Vector3 threatPos = b.Enemy != null ? SafePos(b.Enemy)
                                : (TacticalReflectionCache.BrainEnemyLastSeenRef != null ? TacticalReflectionCache.BrainEnemyLastSeenRef(b) : pos + b.transform.forward * 14f);
                            if (TryComputeWithdrawGoal(b, pos, threatPos, out Vector3 wGoal))
                            {
                                st.WithdrawGoal = wGoal;
                                st.HasWithdrawGoal = true;
                                st.WithdrawGoalUntil = Time.time + 2.8f;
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
                        Vector3 enemyPos = SafePos(b.Enemy);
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

                // 4. Deep Prisoner Liberation / Return-to-Combat check
                if (b.Captive != CombatBrain.Captivity.None && ModConfig.EnablePrisonerOverhaul.Value)
                {
                    CombatBrain curCaptor = st.PlayerCaptor != null ? st.PlayerCaptor : b.Captor;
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
                    }
                    else
                    {
                        st.UnguardedSeconds = 0f;
                    }

                    CarriedRifle nearLoose = WeaponDropPickupSystem.FindNearestLooseWeapon(pos, 10.5f);
                    bool hasConcealed = !st.CompletelyDisarmed && ((b.Sidearm != null && !b.Sidearm.Empty) || b.Grenades > 0);
                    var libDec = PrisonerModel.EvaluatePrisonerLiberation(new PrisonerLiberationInput
                    {
                        Archetype = st.Traits.Archetype,
                        PowCommand = st.PowCommand,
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
                        WitnessedPowExecution = st.Memory.WitnessedPowExecution
                    });

                    if (libDec.ShouldLiberate)
                    {
                        LiberatePrisoner(b, st, pos, libDec, nearLoose);
                    }
                }

                // 5. Anti-stuck monitor for moving AI
                if (antiStuckOn && !b.PlayerControlled && b.Body != null)
                {
                    UpdateAntiStuck(b, st, pos, dt);
                }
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

        private void UpdateAntiStuck(CombatBrain b, SoldierTacticalState st, Vector3 pos, float dt)
        {
            ArenaTarget body = b.Body;
            CombatOrders orders = body.Orders;
            bool tryingToMove = orders.Active && orders.Move && orders.Speed > 0.25f
                && body.Phase == ActiveRagdollPhase.Walking
                && body.Moving == ArenaTarget.MoveKind.None
                && b.Current != CombatBrain.Mode.Aid
                && b.Current != CombatBrain.Mode.Treat
                && b.Current != CombatBrain.Mode.Down;

            if (!tryingToMove)
            {
                st.StuckTimer = 0f;
                st.StuckEscalation = 0;
                st.LastProgressPos = pos;
                return;
            }

            Vector3 flatDelta = pos - st.LastProgressPos;
            flatDelta.y = 0f;
            float moved = flatDelta.magnitude;

            if (moved >= 0.65f)
            {
                if (st.CurrentlyStuck && moved >= 1.2f)
                {
                    st.CurrentlyStuck = false;
                    TacticalTelemetry.RecoveredStuckCount++;
                }
                st.LastProgressPos = pos;
                st.StuckTimer = 0f;
                st.StuckEscalation = 0;
                return;
            }

            st.StuckTimer += dt;
            if (st.StuckTimer < 2.0f) return;

            // Stuck detected! Escalate recovery cleanly
            st.StuckTimer = 0.6f;
            st.StuckEscalation++;

            if (!st.CurrentlyStuck && Time.time - st.LastStuckCountedAt > 6f)
            {
                st.CurrentlyStuck = true;
                st.LastStuckCountedAt = Time.time;
                TacticalTelemetry.RecordStuck(st.InstanceId, $"{b.name} stuck in {b.Current} at ({pos.x:0.0},{pos.y:0.0},{pos.z:0.0})");
            }

            Vector3 dir = orders.MoveTo - pos;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.01f) dir = body.Body.Chest.transform.forward;
            dir.y = 0f;
            dir = dir.sqrMagnitude > 0.001f ? dir.normalized : Vector3.forward;

            if (st.StuckEscalation == 1)
            {
                // Level 1: Vault/Jump low trench lip / debris + snap path to NavMesh
                body.TryMove(dir, jumpIfNothing: true);
                ClearDestination(b);
            }
            else if (st.StuckEscalation == 2)
            {
                // Level 2: Probe BOTH +perp and -perp (plus forward diagonals) via NavMesh.SamplePosition + unobstructed raycast!
                Vector3 rightPerp = Vector3.Cross(Vector3.up, dir);
                if (rightPerp.sqrMagnitude < 0.001f) rightPerp = Vector3.right;
                rightPerp.Normalize();
                float pref = ((st.InstanceId & 1) == 0) ? 1f : -1f;

                Vector3 p1 = pos + rightPerp * (pref * 4.5f) - dir * 1.2f;
                Vector3 p2 = pos - rightPerp * (pref * 4.5f) - dir * 1.2f;
                Vector3 p3 = pos + (dir * 0.72f + rightPerp * (pref * 0.72f)) * 4.6f;
                Vector3 p4 = pos + (dir * 0.72f - rightPerp * (pref * 0.72f)) * 4.6f;

                Vector3 chosenDetour = Vector3.zero;
                bool foundClear = false;
                Vector3 rayStart = pos + Vector3.up * 0.9f;

                for (int c = 0; c < 4; c++)
                {
                    Vector3 cand = c == 0 ? p1 : (c == 1 ? p2 : (c == 2 ? p3 : p4));
                    if (!NavMesh.SamplePosition(cand, out NavMeshHit hit, 4.5f, -1)) continue;
                    Vector3 flatToHit = hit.position - pos; flatToHit.y = 0f;
                    if (flatToHit.magnitude < 1.2f) continue;

                    Vector3 rayEnd = hit.position + Vector3.up * 0.9f;
                    bool physClear = !Physics.Linecast(rayStart, rayEnd, -261, QueryTriggerInteraction.Ignore);
                    bool navClear = !NavMesh.Raycast(pos, hit.position, out NavMeshHit _, -1);
                    if (physClear && navClear)
                    {
                        chosenDetour = hit.position;
                        foundClear = true;
                        break;
                    }
                    if (!foundClear && chosenDetour == Vector3.zero && physClear)
                    {
                        chosenDetour = hit.position;
                    }
                }

                if (foundClear || chosenDetour != Vector3.zero)
                {
                    st.ActiveDetourTarget = chosenDetour;
                    st.DetourUntil = Time.time + 2.4f;
                }
                ReleaseCover(b);
                ClearDestination(b);
            }
            else
            {
                // Level 3: Snap toward nearest valid NavMesh position via gentle physical impulse + opposite detour
                if (NavMesh.SamplePosition(pos, out NavMeshHit navHit, 6f, -1))
                {
                    Vector3 pull = navHit.position - pos;
                    if (pull.magnitude > 0.4f && pull.magnitude < 5.5f && body.Body != null && body.Body.Pelvis != null && body.Body.Pelvis.Body != null)
                    {
                        Vector3 stepDir = pull.normalized;
                        body.Body.Pelvis.Body.AddForce((stepDir * 3.5f + Vector3.up * 2.5f), ForceMode.VelocityChange);
                    }
                    st.ActiveDetourTarget = navHit.position + Vector3.Cross(Vector3.up, dir) * 3.5f;
                    st.DetourUntil = Time.time + 2.6f;
                }
                st.StuckEscalation = 0;
                ClearDestination(b);
            }
        }

        private void StepSquadCoordination()
        {
            if (!ModConfig.EnableTacticalCoordination.Value) return;
            var all = CombatBrain.All;
            if (all.Count < 2) return;

            teamList0.Clear();
            teamList1.Clear();
            for (int i = 0; i < all.Count; i++)
            {
                CombatBrain b = all[i];
                if (b == null || !b.Alive || b.Captive != CombatBrain.Captivity.None || b.PlayerControlled) continue;
                if (b.Team == 0) teamList0.Add(b);
                else teamList1.Add(b);
            }

            if ((coordStepParity++ & 1) == 0)
            {
                CoordinateTeam(0, teamList0);
                CoordinateTeam(1, teamList1);
            }
            else
            {
                CoordinateTeam(1, teamList1);
                CoordinateTeam(0, teamList0);
            }
        }

        private void CoordinateTeam(int team, List<CombatBrain> squad)
        {
            int count = squad.Count;
            if (count == 0) return;

            // Find known enemy center for this team
            Vector3 enemySum = Vector3.zero;
            int enemyRefs = 0;
            CombatBrain primarySpottedEnemy = null;

            for (int i = 0; i < count; i++)
            {
                CombatBrain b = squad[i];
                if (b.Enemy != null && b.Enemy.Alive && b.Enemy.Captive == CombatBrain.Captivity.None)
                {
                    enemySum += SafePos(b.Enemy);
                    enemyRefs++;
                    if (primarySpottedEnemy == null) primarySpottedEnemy = b.Enemy;
                }
            }

            Vector3 threatCenter = enemyRefs > 0 ? enemySum / enemyRefs : Vector3.zero;
            bool hasThreat = enemyRefs > 0;

            bool anyFlankerMoving = false;

            for (int i = 0; i < count; i++)
            {
                CombatBrain b = squad[i];
                SoldierTacticalState st = GetState(b);
                st.SquadSlot = i;

                bool isMedic = b.Duty == CombatBrain.Role.Medic;
                bool isHeavy = b.Duty == CombatBrain.Role.Gunner || b.Duty == CombatBrain.Role.Sniper;
                st.Role = TacticalCoordinatorModel.AssignRole(i, count, isMedic, isHeavy);

                // Realistic vocal Squad Intel sharing ("Контакт! Вижу противника / группу в том секторе!")
                // Replaces telepathic GPS Reveal(): passes fuzzy estimated sector that decays in 8-13s and forgets on distraction!
                if (b.Enemy != null && b.Enemy.Alive && b.EnemyVisible && b.Enemy.Captive == CombatBrain.Captivity.None)
                {
                    Vector3 spotterPos = SafePos(b);
                    Vector3 enemyPos = SafePos(b.Enemy);
                    bool conscious = b.Body == null || b.Body.Vitals == null || b.Body.Vitals.Consciousness >= 0.35f;

                    int groupCount = 1;
                    SoldierGrid.QueryRadius(enemyPos.x, enemyPos.z, 11f, queryScratch);
                    for (int g = 0; g < queryScratch.Count; g++)
                    {
                        CombatBrain eo = queryScratch[g];
                        if (eo != null && eo != b.Enemy && eo.Alive && eo.Team != team && eo.Captive == CombatBrain.Captivity.None)
                            groupCount++;
                    }

                    if (st.SquadIntel.TryEmitSpotCallout(new SpotCalloutInput
                    {
                        SpotterId = st.InstanceId,
                        SpotterPos = ToSim(spotterPos),
                        EnemyActualPos = ToSim(enemyPos),
                        NearbyEnemiesAtTarget = groupCount,
                        NowSec = Time.time,
                        SpotterAlive = b.Alive,
                        SpotterConscious = conscious,
                        EnemyCurrentlyVisible = true,
                        ThroatDamaged = st.Anatomy.ThroatDamaged || st.NeckWound.Active,
                        MouthJawDamaged = st.Anatomy.MouthJawDamaged,
                        LungDamaged = st.Anatomy.LungDamaged,
                        WindKnockedOut = st.Anatomy.WindKnockedOutSec > 0f,
                        SpotterStress01 = Mathf.Clamp01(b.Suppression)
                    }, out float vocalRangeM))
                    {
                        VoiceSoundManager.Instance?.TryPlaySoldierVoice(b, VoiceCategory.SquadContactCallout);
                        int recipients = 0;
                        float rangeSq = vocalRangeM * vocalRangeM;
                        for (int m = 0; m < count; m++)
                        {
                            CombatBrain mate = squad[m];
                            if (mate == null || mate == b || !mate.Alive) continue;
                            if (mate.Enemy != null && mate.EnemyVisible) continue; // Already fighting own visible target!

                            Vector3 matePos = SafePos(mate);
                            if ((matePos - spotterPos).sqrMagnitude > rangeSq) continue;

                            SoldierTacticalState mst = GetState(mate);
                            if (mst.LastPose.WinningState >= ExclusivePoseState.DefensiveHandShield) continue;

                            mst.SquadIntel.ReceiveSquadCallout(
                                st.InstanceId,
                                ToSim(matePos),
                                ToSim(enemyPos),
                                groupCount,
                                Mathf.Clamp01(mate.Suppression),
                                (mst.Traits.Courage + mst.Traits.Discipline) * 0.5f,
                                Time.time,
                                UnityEngine.Random.Range(1, int.MaxValue));
                            mst.LastSquadReport = mst.SquadIntel.CurrentReport;

                            Vector3 fuzzyWorld = ToUnity(mst.LastSquadReport.EstimatedPos);
                            if (TacticalReflectionCache.BrainHeardAtRef != null) TacticalReflectionCache.BrainHeardAtRef(mate) = fuzzyWorld;
                            if (TacticalReflectionCache.BrainHeardTimeRef != null) TacticalReflectionCache.BrainHeardTimeRef(mate) = Time.time;
                            recipients++;
                        }
                        if (recipients > 0)
                        {
                            TacticalTelemetry.SquadIntelCalloutsShared++;
                        }
                    }
                }

                // Assign orthogonal flanking waypoints for flankers during active firefights / advances (supports CQB rooms >= 9m!)
                if (hasThreat && (st.Role == FireteamRole.FlankLeft || st.Role == FireteamRole.FlankRight)
                    && b.Attack && st.LastMorale.State < MoraleState.Breaking)
                {
                    Vector3 unitPos = SafePos(b);
                    float distToThreat = Vector3.Distance(unitPos, threatCenter);
                    if (distToThreat > 9f && distToThreat < 110f)
                    {
                        bool isCqb = distToThreat < 24f;
                        float flankOffset = isCqb ? 10f : 22f;
                        float arriveSq = isCqb ? 9f : 49f;

                        if (!st.HasFlankWaypoint || Time.time - st.FlankWaypointSetAt > (isCqb ? 8f : 12f)
                            || (st.FlankWaypoint - unitPos).sqrMagnitude < arriveSq)
                        {
                            Vector3 probe;
                            if (distToThreat >= 10.2f)
                            {
                                SimVec3 raw = TacticalCoordinatorModel.ComputeFlankWaypoint(ToSim(unitPos), ToSim(threatCenter), st.Role, flankOffset);
                                probe = ToUnity(raw);
                            }
                            else
                            {
                                // Close CQB flank (9..10.2m): compute orthogonal room/corridor swing directly
                                Vector3 toT = threatCenter - unitPos; toT.y = 0f;
                                Vector3 fwd = toT.sqrMagnitude > 0.01f ? toT.normalized : b.transform.forward;
                                Vector3 right = new Vector3(fwd.z, 0f, -fwd.x);
                                float side = st.Role == FireteamRole.FlankLeft ? -1f : 1f;
                                probe = unitPos + fwd * (distToThreat * 0.55f) + right * (Mathf.Min(flankOffset, distToThreat * 0.55f) * side);
                            }

                            if (NavMesh.SamplePosition(probe, out NavMeshHit hit, isCqb ? 5.5f : 8f, -1))
                            {
                                // Avoid placing flank waypoint inside a recent killzone
                                if (TacticalCoordinatorModel.KillzonePenalty(ToSim(hit.position), Killzones[team], Time.time) < 12f)
                                {
                                    st.FlankWaypoint = hit.position;
                                    st.HasFlankWaypoint = true;
                                    st.FlankWaypointSetAt = Time.time;
                                }
                            }
                        }
                        if (st.HasFlankWaypoint && (st.FlankWaypoint - unitPos).sqrMagnitude > arriveSq)
                        {
                            anyFlankerMoving = true;
                        }
                    }
                    else
                    {
                        st.HasFlankWaypoint = false;
                    }
                }
                else
                {
                    st.HasFlankWaypoint = false;
                }
            }

            // Bounding overwatch: when flankers are moving, Base-of-Fire units lay down covering fire!
            if (anyFlankerMoving && TacticalReflectionCache.BrainCallCoveringFire != null)
            {
                for (int i = 0; i < count; i++)
                {
                    CombatBrain b = squad[i];
                    SoldierTacticalState st = GetState(b);
                    if (st.Role == FireteamRole.BaseOfFire && b.Enemy != null)
                    {
                        try { TacticalReflectionCache.BrainCallCoveringFire(b, 6f); }
                        catch (Exception ex) { ModDiagnostics.LogCaught("TacticalMgr.CallCoverFire", ex); }
                        break;
                    }
                }
            }
        }

        // =========================================================================
        //  PLAYER PRISONER INTERACTION (Key Y): Interactive Command Menu + Full Disarm
        // =========================================================================
        public void ClosePowMenu()
        {
            ActivePowMenuTarget = null;
            PowMenuExpiresAt = 0f;
        }

        public static int DisarmCompletely(CombatBrain target)
        {
            return DisarmCompletely(target, out _);
        }

        public static int DisarmCompletely(CombatBrain target, out bool foiledFakeSurrender)
        {
            foiledFakeSurrender = false;
            if (target == null || target.Body == null) return 0;
            int dropped = 0;
            Transform chest = target.Body.Body != null && target.Body.Body.Chest != null
                ? target.Body.Body.Chest.transform : target.transform;
            Vector3 tossBase = chest.right * 1.15f + Vector3.up * 0.55f;

            void DropSlot(CarriedRifle slot, Vector3 toss)
            {
                if (slot == null) return;
                if (WeaponDropPickupSystem.DropWeaponToWorld(target, slot, toss, autoSwitchNext: false))
                {
                    dropped++;
                }
            }

            CarriedRifle active = target.Body.Rifle;
            if (active != null && active != target.Primary && active != target.Sidearm && active != target.Shotgun && active != target.Launcher)
            {
                DropSlot(active, tossBase);
            }

            DropSlot(target.Primary, tossBase);
            DropSlot(target.Sidearm, -chest.right * 0.9f + Vector3.up * 0.45f);
            DropSlot(target.Shotgun, chest.forward * 0.8f + Vector3.up * 0.5f);
            DropSlot(target.Launcher, -chest.forward * 0.8f + Vector3.up * 0.6f);

            if (target.Grenades > 0)
            {
                dropped += target.Grenades;
                target.Grenades = 0;
            }

            SoldierTacticalState st = Instance?.GetState(target);
            if (st != null)
            {
                if (st.Perfidy == PerfidyState.FakingSurrender)
                {
                    st.Perfidy = PerfidyState.FoiledByDisarm;
                    foiledFakeSurrender = true;
                }
                st.CompletelyDisarmed = true;
            }
            return dropped;
        }

        /// <summary>
        /// Executes an explicit player prisoner command:
        /// 1 = Follow Escort, 2 = Kneel Down, 3 = Lie Prone, 4 = Drop ALL Weapons & Grenades,
        /// 5 = Send to Rear POW Point, 6 = Release Prisoner (Mercy)
        /// </summary>
        public void ExecutePowAction(CombatBrain target, int actionId)
        {
            BattleDirector dir = BattleDirector.Instance;
            if (dir == null || target == null || !target.Alive) { ClosePowMenu(); return; }
            CombatBrain player = dir.Possessed;
            Vector3 playerPos = player != null ? SafePos(player) : SafePos(target);
            SoldierTacticalState st = GetState(target);

            if (target.Captive == CombatBrain.Captivity.None)
            {
                ClosePowMenu();
                return;
            }

            target.CaptivityDecided = true;
            if (player != null)
            {
                target.Captor = player;
                st.PlayerCaptor = player;
                st.OriginalCaptor = player;
                st.CaptorWasAlive = player.Alive;
                st.CaptorNeutralizedAt = -100f;
            }

            VoiceCategory cmdCat = actionId == 1 ? VoiceCategory.PowCmdFollow
                : (actionId == 2 ? VoiceCategory.PowCmdKneel
                : (actionId == 3 ? VoiceCategory.PowCmdProne
                : (actionId == 4 ? VoiceCategory.PowCmdDisarm
                : (actionId == 5 ? VoiceCategory.PowCmdRear : VoiceCategory.PowCmdRelease))));
            Audio.VoiceSoundManager.Instance?.TryPlayPlayerCommandVoice(player, cmdCat);
            if (actionId >= 1 && actionId <= 4)
            {
                Audio.VoiceSoundManager.Instance?.TryPlaySoldierVoice(target, VoiceCategory.PleadMercy);
            }

            switch (actionId)
            {
                case 1: // Follow Me!
                    st.PowCommand = PrisonerCommand.FollowEscort;
                    target.Body?.HoldKneel(false, default(Vector3));
                    target.Captive = CombatBrain.Captivity.Escorted;
                    target.PrisonPoint = playerPos;
                    TacticalTelemetry.EscortEvents++;
                    dir.Notice?.Invoke($"Пленный {target.name}: ИДЁТ ЗА ВАМИ (Конвой)");
                    break;

                case 2: // Kneel Down!
                    st.PowCommand = PrisonerCommand.KneelDown;
                    target.Captive = CombatBrain.Captivity.Held;
                    st.PowHoldPosition = SafePos(target);
                    target.PrisonPoint = st.PowHoldPosition;
                    dir.Notice?.Invoke($"Пленный {target.name}: НА КОЛЕНИ! (Руки за голову)");
                    break;

                case 3: // Lie Prone!
                    st.PowCommand = PrisonerCommand.LieProne;
                    target.Body?.HoldKneel(false, default(Vector3));
                    target.Captive = CombatBrain.Captivity.Held;
                    st.PowHoldPosition = SafePos(target);
                    target.PrisonPoint = st.PowHoldPosition;
                    if (target.Body != null && !target.Body.Prone)
                    {
                        target.Body.GoProne();
                    }
                    dir.Notice?.Invoke($"Пленный {target.name}: ЛЁГ НА ЗЕМЛЮ!");
                    break;

                case 4: // Drop ALL weapons, pistol, RPG, grenades (and foil fake surrender!)
                    int items = DisarmCompletely(target, out bool foiled);
                    if (foiled)
                    {
                        dir.Notice?.Invoke($"ОБЫСК: У {target.name} НАЙДЕНО И ИЗЪЯТО СКРЫТОЕ ОРУЖИЕ ({items} ед.)! Обман предотвращён!");
                    }
                    else
                    {
                        dir.Notice?.Invoke(items > 0
                            ? $"Пленный {target.name} СБРОСИЛ ВСЁ ОРУЖИЕ и гранаты ({items} ед.)!"
                            : $"Пленный {target.name} уже полностью безоружен.");
                    }
                    break;

                case 5: // Send to Rear POW point
                    st.PowCommand = PrisonerCommand.MarchToRearPowPoint;
                    target.Body?.HoldKneel(false, default(Vector3));
                    target.Captive = CombatBrain.Captivity.Escorted;
                    Vector3 rear = dir.BasePoint(player != null ? player.Team : (1 - target.Team));
                    target.PrisonPoint = rear;
                    st.PlayerCaptor = null;
                    TacticalTelemetry.EscortEvents++;
                    dir.Notice?.Invoke($"Пленный {target.name}: ОТПРАВЛЕН В ТЫЛ");
                    break;

                case 6: // Release (Mercy!)
                    st.PowCommand = PrisonerCommand.Released;
                    target.Body?.HoldKneel(false, default(Vector3));
                    DisarmCompletely(target);
                    target.Captor = null;
                    st.PlayerCaptor = null;
                    st.OriginalCaptor = null;
                    st.CaptorWasAlive = false;
                    st.TargetedByFriendlyCommissar = false;
                    target.Captive = CombatBrain.Captivity.Held;
                    target.PrisonPoint = dir.BasePoint(target.Team);
                    NotifyEnemyMercy(target.Team, SafePos(target));
                    dir.Notice?.Invoke($"Пленный {target.name} ОТПУЩЕН (безоружный уходит; милосердие повышает шанс сдачи врагов!)");
                    break;
            }

            ClosePowMenu();
        }

        private void HandlePlayerPrisonerInput()
        {
            if (!ModConfig.EnablePrisonerOverhaul.Value) return;
            if (SandboxEditor.Typing) return;

            // Handle quick 1-6 selection while the compact Y POW command HUD is open!
            if (IsPowMenuOpen)
            {
                if (Input.GetKeyDown(KeyCode.Escape)) { ClosePowMenu(); return; }
                if (Input.GetKeyDown(KeyCode.Alpha1)) { ExecutePowAction(ActivePowMenuTarget, 1); return; }
                if (Input.GetKeyDown(KeyCode.Alpha2)) { ExecutePowAction(ActivePowMenuTarget, 2); return; }
                if (Input.GetKeyDown(KeyCode.Alpha3)) { ExecutePowAction(ActivePowMenuTarget, 3); return; }
                if (Input.GetKeyDown(KeyCode.Alpha4)) { ExecutePowAction(ActivePowMenuTarget, 4); return; }
                if (Input.GetKeyDown(KeyCode.Alpha5)) { ExecutePowAction(ActivePowMenuTarget, 5); return; }
                if (Input.GetKeyDown(KeyCode.Alpha6)) { ExecutePowAction(ActivePowMenuTarget, 6); return; }
            }

            if (!Input.GetKeyDown(ModConfig.PrisonerCommandKey.Value)) return;

            BattleDirector dir = BattleDirector.Instance;
            if (dir == null || dir.Mode != BattleDirector.ViewMode.Possessed || dir.Possessed == null || !dir.Possessed.Alive)
                return;

            CombatBrain player = dir.Possessed;
            Camera cam = dir.View != null ? dir.View : Camera.main;
            if (cam == null) return;

            Vector3 camPos = cam.transform.position;
            Vector3 camFwd = cam.transform.forward;
            Vector3 playerPos = SafePos(player);

            // Find best enemy/prisoner in view cone within 24m
            CombatBrain bestTarget = null;
            float bestScore = float.MaxValue;
            SoldierGrid.QueryRadius(playerPos.x, playerPos.z, 25f, queryScratch);
            for (int i = 0; i < queryScratch.Count; i++)
            {
                CombatBrain c = queryScratch[i];
                if (c == null || !c.Alive || c.Team == player.Team) continue;
                Vector3 cPos = SafePos(c) + Vector3.up * 0.5f;
                Vector3 toC = cPos - camPos;
                float dist = toC.magnitude;
                if (dist > 25f || dist < 0.4f) continue;
                float ang = Vector3.Angle(camFwd, toC / dist);
                if (ang > 36f) continue;
                float sc = dist + ang * 0.4f;
                if (sc < bestScore) { bestScore = sc; bestTarget = c; }
            }

            if (bestTarget == null)
            {
                ClosePowMenu();
                dir.Notice?.Invoke("Нет противника/пленного в прицеле (подойдите ближе 24м и нажмите Y)");
                return;
            }

            SoldierTacticalState st = GetState(bestTarget);
            if (bestTarget.Captive != CombatBrain.Captivity.None)
            {
                // Toggle interactive prisoner command menu (1=За мной, 2=На колени, 3=Лечь, 4=Сбросить всё, 5=В тыл, 6=Отпустить)
                if (IsPowMenuOpen && ActivePowMenuTarget == bestTarget)
                {
                    ClosePowMenu();
                }
                else
                {
                    ActivePowMenuTarget = bestTarget;
                    PowMenuExpiresAt = Time.unscaledTime + 7.0f;
                }
                return;
            }

            // Active enemy: check if they witnessed a POW execution!
            if (st.Memory.WitnessedPowExecution)
            {
                st.Morale.OnObjectiveCaptured();
                dir.Notice?.Invoke($"{bestTarget.name} ВИДЕЛ расстрел пленного и НИКОГДА НЕ СДАСТСЯ! Сражается до конца!");
                return;
            }

            // Demand surrender from active enemy!
            Audio.VoiceSoundManager.Instance?.TryPlayPlayerCommandVoice(player, VoiceCategory.PowDemandSurrender);
            st.Morale.OnSurrenderDemand(1.35f);
            st.Suppression.AddCombatShock(0.28f);

            Vector3 tPos = SafePos(bestTarget);
            int enemyAllies = 0;
            int ourNearby = 1;
            SoldierGrid.QueryRadius(tPos.x, tPos.z, 25f, queryScratch);
            for (int i = 0; i < queryScratch.Count; i++)
            {
                CombatBrain o = queryScratch[i];
                if (o == null || o == bestTarget || o == player || !o.Alive || o.Captive != CombatBrain.Captivity.None) continue;
                if (o.Team == bestTarget.Team && o.Body != null && o.Body.Armed) enemyAllies++;
                else if (o.Team == player.Team) ourNearby++;
            }

            bool outOfAmmo = bestTarget.Body != null && bestTarget.Body.Rifle != null && bestTarget.Body.Rifle.Empty;
            bool unarmed = bestTarget.Body == null || !bestTarget.Body.Armed;
            var decision = PrisonerModel.EvaluateSurrender(new SurrenderInput
            {
                Morale = st.Morale.Morale,
                Suppression = Mathf.Max(bestTarget.Suppression, st.LastSuppression.Level),
                InjurySeverity = bestTarget.Severity,
                OutOfAmmo = outOfAmmo,
                Unarmed = unarmed,
                NearbyArmedAllies = enemyAllies,
                NearbyVisibleEnemies = ourNearby,
                NearestEnemyDist = Vector3.Distance(playerPos, tPos),
                DirectDemandShouted = true,
                AimedAtByEnemy = true,
                WitnessedPowExecution = st.Memory.WitnessedPowExecution,
                DistrustPenalty = st.Memory.ComputeSurrenderDistrust(),
                MercyTrustBonus = st.Memory.ComputeMercyTrustBonus(),
                MatchElapsedSec = MatchElapsedSeconds,
                CommanderRallyActive = st.IsRallySteeled,
                CommissarDeterrenceActive = st.IsCommissarDeterred,
                Archetype = st.Traits.Archetype
            });

            if (decision.ShouldSurrender)
            {
                bestTarget.Surrender();
                Audio.VoiceSoundManager.Instance?.TryPlaySoldierVoice(bestTarget, VoiceCategory.PleadMercy);
                EvaluatePerfidyOnSurrender(bestTarget);
                // Drop main rifle immediately; if faking surrender, they secretly keep stowed sidearm/grenade unless player runs [4] Disarm!
                if (st.Perfidy == PerfidyState.FakingSurrender)
                {
                    if (bestTarget.Primary != null)
                        WeaponDropPickupSystem.DropWeaponToWorld(bestTarget, bestTarget.Primary, Vector3.right * 0.9f + Vector3.up * 0.4f);
                }
                else
                {
                    DisarmCompletely(bestTarget);
                }
                bestTarget.Captor = player;
                bestTarget.Captive = CombatBrain.Captivity.Held;
                bestTarget.CaptivityDecided = true;
                bestTarget.PrisonPoint = tPos;
                st.PlayerCaptor = player;
                st.OriginalCaptor = player;
                st.CaptorWasAlive = player != null && player.Alive;
                st.CaptorNeutralizedAt = -100f;
                st.PowCommand = PrisonerCommand.HoldHere;
                ActivePowMenuTarget = bestTarget;
                PowMenuExpiresAt = Time.unscaledTime + 7.0f;
                TacticalTelemetry.SurrenderEvents++;
                dir.Notice?.Invoke($"{bestTarget.name} БРОСИЛ ВИНТОВКУ И СДАЛСЯ! [4] Обыскать/разоружить полностью, [1-6] Приказы!");
            }
            else
            {
                string arch = BotPersonalityModel.ArchetypeNameRu(st.LastDecision.EffectiveArchetype);
                dir.Notice?.Invoke($"{bestTarget.name} [{arch}] отказывается сдаться (мораль {st.Morale.Morale:0}%, подавите его огнём!)");
            }
        }
    }
}
