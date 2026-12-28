using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using DummyWarMod.Simulation;

namespace DummyWarMod.Tests
{
    internal static partial class Program
    {
        // ---------------- BALLISTICS ----------------

        private static void TestBallisticsDistanceAndTransonicDrag()
        {
            // Compare 5.45mm at 0m, 200m, 500m
            SimVec3 pos = SimVec3.Zero;
            SimVec3 vel = new SimVec3(0f, 0f, 890f);
            float e0 = BallisticsModel.EnergyOf(0.0034f, vel.Magnitude);
            float e200 = 0f, e500 = 0f;
            float drop500 = 0f;

            for (int step = 0; step < 3000; step++)
            {
                BallisticsModel.StepFlight(ref pos, ref vel, new SimVec3(3f, 0f, 0f), 0.0014f, -9.81f, 1f / 240f);
                if (e200 == 0f && pos.Z >= 200f) e200 = BallisticsModel.EnergyOf(0.0034f, vel.Magnitude);
                if (e500 == 0f && pos.Z >= 500f) { e500 = BallisticsModel.EnergyOf(0.0034f, vel.Magnitude); drop500 = -pos.Y; break; }
            }
            Assert(e200 > 0f && e500 > 0f && e0 > e200 && e200 > e500,
                $"Energy must strictly decay with distance (e0={e0:0.00}, e200={e200:0.00}, e500={e500:0.00})");
            Assert(drop500 > 0.8f && drop500 < 5.5f, $"Realistic 500m bullet drop expected, got {drop500:0.00}m");
            Assert(pos.X > 0.1f, $"Crosswind must deflect bullet laterally (x={pos.X:0.00}m)");
            // Transonic wave-drag boost check
            Assert(BallisticsModel.EffectiveDrag(0.0014f, 360f) > BallisticsModel.EffectiveDrag(0.0014f, 200f),
                "Transonic drag near Mach 1 must exceed subsonic drag");
        }

        private static void TestBallisticsMaterialPenetration()
        {
            SimVec3 dir = new SimVec3(0f, 0f, 1f);
            SimVec3 norm = new SimVec3(0f, 0f, -1f);
            SimVec3 zeroScatter = SimVec3.Zero;

            // 5.45mm rifle hits 12cm wood door -> MUST penetrate
            var wood = BallisticsModel.EvaluateObstacleImpact(dir, norm, 860f, 0.0034f, 0.12f, ObstacleMaterial.Wood, false, 0.99f, zeroScatter);
            Assert(wood.Penetrated && wood.ExitSpeed > 300f && wood.ExitSpeed < 860f,
                $"Rifle must penetrate 12cm wood (pen={wood.Penetrated}, exit={wood.ExitSpeed:0})");

            // 5.45mm rifle hits 40cm concrete bunker -> MUST stop
            var bunker = BallisticsModel.EvaluateObstacleImpact(dir, norm, 860f, 0.0034f, 0.40f, ObstacleMaterial.Concrete, false, 0.99f, zeroScatter);
            Assert(!bunker.Penetrated, "5.45mm must NOT penetrate 40cm concrete");

            // 7.62x54R heavy round penetrates 15cm brick, whereas 9mm pistol stops!
            var heavyBrick = BallisticsModel.EvaluateObstacleImpact(dir, norm, 830f, 0.0096f, 0.15f, ObstacleMaterial.Brick, false, 0.99f, zeroScatter);
            var pistolBrick = BallisticsModel.EvaluateObstacleImpact(dir, norm, 360f, 0.0075f, 0.15f, ObstacleMaterial.Brick, false, 0.99f, zeroScatter);
            Assert(heavyBrick.Penetrated && !pistolBrick.Penetrated,
                $"7.62x54R should pierce 15cm brick ({heavyBrick.Penetrated}) while 9mm stops ({pistolBrick.Penetrated})");

            // Steel armor stops rifle
            var armor = BallisticsModel.EvaluateObstacleImpact(dir, norm, 880f, 0.004f, 0.05f, ObstacleMaterial.SteelArmor, false, 0.99f, zeroScatter);
            Assert(!armor.Penetrated, "5cm steel armor must stop rifle round");
        }

        private static void TestBallisticsRicochet()
        {
            // 6-degree grazing shot on concrete
            SimVec3 dir = new SimVec3(0.9945f, -0.1045f, 0f).Normalized();
            SimVec3 norm = SimVec3.Up;
            var res = BallisticsModel.EvaluateObstacleImpact(dir, norm, 820f, 0.004f, 0.5f, ObstacleMaterial.Concrete, false, 0.05f, SimVec3.Zero);
            Assert(res.Ricocheted && res.ExitDirection.Y > 0f && res.ExitSpeed < 820f,
                $"Grazing concrete hit should ricochet upward (rico={res.Ricocheted}, y={res.ExitDirection.Y:0.00})");
        }

        private static void TestBallisticsMaterialClassifier()
        {
            Assert(BallisticsModel.ClassifyMaterial("Wood_Crate_01", "Box") == ObstacleMaterial.Wood, "Wood classify");
            Assert(BallisticsModel.ClassifyMaterial("Sandbag_Mat", "Cover") == ObstacleMaterial.EarthSandbag, "Sandbag classify");
            Assert(BallisticsModel.ClassifyMaterial("BTR_Steel", "Hull") == ObstacleMaterial.SteelArmor, "Armor classify");
            Assert(BallisticsModel.ClassifyMaterial("BrickWall", "Wall") == ObstacleMaterial.Brick, "Brick classify");
            Assert(BallisticsModel.ClassifyMaterial("Drywall_Int", "Partition") == ObstacleMaterial.PlasterDrywall, "Drywall classify");
        }

        // ---------------- TACTICAL COORDINATOR ----------------

        private static void TestTacticsRoleAssignment()
        {
            Assert(TacticalCoordinatorModel.AssignRole(0, 6, true, false) == FireteamRole.SupportMedic, "Medic role");
            Assert(TacticalCoordinatorModel.AssignRole(1, 6, false, true) == FireteamRole.BaseOfFire, "Gunner/Sniper BaseOfFire");
            var roles = new HashSet<FireteamRole>();
            for (int i = 0; i < 5; i++) roles.Add(TacticalCoordinatorModel.AssignRole(i, 5, false, false));
            Assert(roles.Contains(FireteamRole.BaseOfFire) && roles.Contains(FireteamRole.FlankLeft)
                && roles.Contains(FireteamRole.FlankRight) && roles.Contains(FireteamRole.AssaultCap),
                "5-man squad must include BaseOfFire, FlankLeft, FlankRight, AssaultCap");
        }

        private static void TestTacticsFlankWaypoints()
        {
            SimVec3 unit = new SimVec3(0f, 0f, 0f);
            SimVec3 enemy = new SimVec3(0f, 0f, 80f);
            SimVec3 left = TacticalCoordinatorModel.ComputeFlankWaypoint(unit, enemy, FireteamRole.FlankLeft, 24f);
            SimVec3 right = TacticalCoordinatorModel.ComputeFlankWaypoint(unit, enemy, FireteamRole.FlankRight, 24f);
            Assert(left.X < -15f && right.X > 15f, $"Flanks should diverge laterally (L.X={left.X:0.0}, R.X={right.X:0.0})");
            Assert(left.Z > 35f && right.Z > 35f, "Flanks should advance forward toward objective");
        }

        private static void TestTacticsCoverAndKillzones()
        {
            var covers = new List<CoverCandidate>
            {
                // Index 0: close, low, inside a recent killzone
                new CoverCandidate { Index = 0, Position = new SimVec3(0f, 0f, 8f), Facing = SimVec3.Forward, ArcDeg = 65f, Low = true },
                // Index 1: slightly farther, high ground (+3m), safe
                new CoverCandidate { Index = 1, Position = new SimVec3(6f, 3f, 10f), Facing = SimVec3.Forward, ArcDeg = 65f, Low = true },
                // Index 2: facing wrong way (back to threat)
                new CoverCandidate { Index = 2, Position = new SimVec3(1f, 0f, 3f), Facing = -SimVec3.Forward, ArcDeg = 65f, Low = true }
            };
            var killzones = new List<KillzoneEntry>
            {
                new KillzoneEntry { Position = new SimVec3(0f, 0f, 8f), Timestamp = 95f, DangerWeight = 2f }
            };
            int picked = TacticalCoordinatorModel.ChooseBestCover(
                SimVec3.Zero, new SimVec3(0f, 0f, 60f), new SimVec3(0f, 0f, 60f),
                FireteamRole.AssaultCap, 25f, covers, killzones, now: 100f);
            Assert(picked == 1, $"Expected high-ground non-killzone cover #1, got #{picked}");
        }

        private static void TestTacticsCapturePriorityAndInterior()
        {
            var points = new List<CapturePointState>
            {
                new CapturePointState { Index = 0, Position = new SimVec3(0f, 0f, 40f), Radius = 8f, Owner = 1, NearbyEnemies = 5, StuckSeconds = 60f },
                new CapturePointState { Index = 1, Position = new SimVec3(30f, 0f, 55f), Radius = 8f, Owner = -1, NearbyEnemies = 0, StuckSeconds = 0f }
            };
            int best = TacticalCoordinatorModel.ChooseCapturePriority(0, SimVec3.Zero, points);
            Assert(best == 1, $"Should pivot from stalled heavily-defended point 0 to open neutral point 1 (got {best})");

            SimVec3 slot = TacticalCoordinatorModel.ComputeCaptureInteriorSlot(points[1].Position, points[1].Radius, 4);
            float d = SimVec3.FlatDistance(slot, points[1].Position);
            Assert(d < points[1].Radius * 0.75f, $"Capture interior slot must be well inside radius ({d:0.0}m / {points[1].Radius}m)");
        }

        // ---------------- SPATIAL GRID ----------------

        private static void TestSpatialGridAccuracyAndSpeed()
        {
            var rng = new SimRng(42);
            var grid = new SpatialGrid<int>(12f);
            var pts = new (float x, float z)[200];
            for (int i = 0; i < 200; i++)
            {
                pts[i] = (rng.Range(-120f, 120f), rng.Range(-120f, 120f));
                grid.Insert(i, pts[i].x, pts[i].z);
            }

            var found = new List<int>(32);
            Stopwatch sw = Stopwatch.StartNew();
            for (int q = 0; q < 200; q++)
            {
                grid.QueryRadius(pts[q].x, pts[q].z, 18f, found);
                // Verify exact match against brute-force on first 25 queries
                if (q < 25)
                {
                    int brute = 0;
                    for (int j = 0; j < 200; j++)
                    {
                        float dx = pts[j].x - pts[q].x;
                        float dz = pts[j].z - pts[q].z;
                        if (dx * dx + dz * dz <= 18f * 18f) brute++;
                    }
                    Assert(found.Count == brute, $"SpatialGrid mismatch at q={q}: grid={found.Count}, brute={brute}");
                }
            }
            sw.Stop();
            Assert(sw.ElapsedMilliseconds < 25, $"200 SpatialGrid queries took too long: {sw.ElapsedMilliseconds}ms");
        }

        // ---------------- PHYSICS / AI LOD ----------------

        private static void TestPhysicsAiLodScaling()
        {
            var b10 = PhysicsAiLodModel.ComputeBudget(20, 1, 0.2f);
            var b100 = PhysicsAiLodModel.ComputeBudget(200, 2, 0.7f);
            Assert(b100.MaxActiveRagdolls < b10.MaxActiveRagdolls, "100v100 must tighten active ragdoll cap");
            Assert(b100.MaxPathsPerFrame > b10.MaxPathsPerFrame, "100v100 must increase pathfinding budget above vanilla 2/frame");
            Assert(b100.DisableWoundDecals, "100v100 must disable wound decals to save RAM/draw calls");

            var near = PhysicsAiLodModel.EvaluateSoldier(10f, 2, 200, false, false, 0f, true, 2, 1, in b100);
            var overCap = PhysicsAiLodModel.EvaluateSoldier(95f, 80, 200, false, false, 0f, false, 2, 2, in b100);
            var deadFresh = PhysicsAiLodModel.EvaluateSoldier(20f, 5, 200, false, true, 15f, false, 2, 2, in b100);
            var deadOld = PhysicsAiLodModel.EvaluateSoldier(20f, 5, 200, false, true, 65f, false, 2, 2, in b100);

            Assert(near.Tier == PhysicsLodTier.NearFull && near.AiTickDivisor == 1, "Near combat soldier must stay NearFull");
            Assert(overCap.Tier == PhysicsLodTier.UltraFarMinimal && overCap.AiTickDivisor >= 8 && overCap.SimplifiedVision,
                $"Far over-budget soldier must downgrade (tier={overCap.Tier}, div={overCap.AiTickDivisor})");
            Assert(deadFresh.Tier == PhysicsLodTier.FrozenCorpse, "Corpse at 15s (<60s) must remain tangible FrozenCorpse");
            Assert(deadOld.Tier == PhysicsLodTier.StaticCorpse, "Old corpse (>=60s) must become StaticCorpse");
        }

        private static void TestCorpseNeverFreezesUprightOrMidFall()
        {
            var b = PhysicsAiLodModel.ComputeBudget(80, 2, 0.5f);

            // Fresh corpse (0.2s) over MaxDynamicCorpses cap -> MUST NOT freeze mid-air or standing!
            var midFall = PhysicsAiLodModel.EvaluateSoldier(12f, 25, 80, false, true, 0.2f, corpseSettledOnGround: false, false, 2, 2, in b);
            Assert(midFall.Tier != PhysicsLodTier.FrozenCorpse && midFall.Tier != PhysicsLodTier.StaticCorpse,
                $"Fresh mid-fall corpse must stay dynamic, got {midFall.Tier}");

            // Even after 12 seconds, if corpse is still upright/not settled -> MUST NOT freeze!
            var stuckUpright = PhysicsAiLodModel.EvaluateSoldier(25f, 25, 80, false, true, 12f, corpseSettledOnGround: false, false, 2, 2, in b);
            Assert(stuckUpright.Tier != PhysicsLodTier.FrozenCorpse && stuckUpright.Tier != PhysicsLodTier.StaticCorpse,
                $"Unsettled upright corpse must NOT freeze/static, got {stuckUpright.Tier}");

            // Close settled corpse at 20s (<60s) stays FrozenCorpse (tangible); after 61s becomes StaticCorpse even at 2m!
            var nearSettled20s = PhysicsAiLodModel.EvaluateSoldier(2f, 2, 80, false, true, 20f, corpseSettledOnGround: true, false, 2, 2, in b);
            Assert(nearSettled20s.Tier == PhysicsLodTier.FrozenCorpse, $"Close settled corpse at 20s should stay tangible FrozenCorpse, got {nearSettled20s.Tier}");
            var nearSettled61s = PhysicsAiLodModel.EvaluateSoldier(2f, 2, 80, false, true, 61f, corpseSettledOnGround: true, false, 2, 2, in b);
            Assert(nearSettled61s.Tier == PhysicsLodTier.StaticCorpse, $"Close settled corpse after 60s should become StaticCorpse even near player, got {nearSettled61s.Tier}");

            // Far settled corpse at 55s (<60s) stays tangible FrozenCorpse; after 65s (>=60s) becomes StaticCorpse
            var farSettled55s = PhysicsAiLodModel.EvaluateSoldier(28f, 10, 80, false, true, 55f, corpseSettledOnGround: true, false, 2, 2, in b);
            Assert(farSettled55s.Tier == PhysicsLodTier.FrozenCorpse, $"Corpse at 55s must stay tangible FrozenCorpse, got {farSettled55s.Tier}");
            var farSettled65s = PhysicsAiLodModel.EvaluateSoldier(28f, 10, 80, false, true, 65f, corpseSettledOnGround: true, false, 2, 2, in b);
            Assert(farSettled65s.Tier == PhysicsLodTier.StaticCorpse, $"Far settled corpse after 60s should become StaticCorpse, got {farSettled65s.Tier}");
        }

        private static void TestBotPersonalityAndSituationalDecisions()
        {
            // Verify archetype diversity across seeds
            var seen = new HashSet<BotArchetype>();
            for (int s = 1; s <= 120; s++)
            {
                seen.Add(BotPersonalityModel.GenerateTraits(s, false, false).Archetype);
            }
            Assert(seen.Count >= 5, $"Generator should produce all 5 base archetypes (got {seen.Count})");

            // Aggressive bot vs suppressed close enemy -> AggressivePush + grenade
            var aggro = new BotTraits { Archetype = BotArchetype.Aggressive, Aggression = 0.9f, Caution = 0.3f, SelfPreservation = 0.35f, Initiative = 0.85f, BaseTrust = 0.5f };
            var memClean = new WitnessMemory();
            var dPush = BotPersonalityModel.EvaluateSituation(in aggro, memClean, new SituationInput
            {
                Morale = 80f, Suppression = 0.15f, NearbyAllies = 2, NearbyEnemies = 1, NearestEnemyDist = 14f,
                HasCover = true, HasGrenades = true, EnemySuppressedOrReloading = true, InCloseQuarters = true
            });
            Assert(dPush.Intent == TacticalIntent.AggressivePush && dPush.WantThrowGrenade,
                $"Aggressive bot should push & grenade suppressed foe (got {dPush.Intent}, gren={dPush.WantThrowGrenade})");

            // Cautious bot heavily outnumbered without cover -> TacticalWithdraw
            var cautious = new BotTraits { Archetype = BotArchetype.Cautious, Aggression = 0.35f, Caution = 0.85f, SelfPreservation = 0.85f, Initiative = 0.5f, BaseTrust = 0.7f };
            var dRetreat = BotPersonalityModel.EvaluateSituation(in cautious, memClean, new SituationInput
            {
                Morale = 40f, Suppression = 0.55f, NearbyAllies = 0, NearbyEnemies = 4, NearestEnemyDist = 18f,
                HasCover = false, HasGrenades = true, InCloseQuarters = false
            });
            Assert(dRetreat.Intent == TacticalIntent.TacticalWithdraw, $"Outnumbered exposed cautious bot should tactically withdraw (got {dRetreat.Intent})");

            // Cautious bot in cover in CQB room -> AmbushCorner
            var dAmbush = BotPersonalityModel.EvaluateSituation(in cautious, memClean, new SituationInput
            {
                Morale = 78f, Suppression = 0.1f, NearbyAllies = 1, NearbyEnemies = 1, NearestEnemyDist = 12f,
                HasCover = true, HasGrenades = false, InCloseQuarters = true
            });
            Assert(dAmbush.Intent == TacticalIntent.AmbushCorner, $"Cautious bot in CQB cover should ambush corner (got {dAmbush.Intent})");
        }

        private static void TestWitnessedPowExecutionRefusesSurrenderForever()
        {
            var mem = new WitnessMemory();
            mem.RecordPowExecutionWitnessed(directSight: true, currentTime: 10f);
            Assert(!mem.NeverSurrender && mem.WitnessedPowExecution && mem.VengeanceRage >= 0.99f,
                "Direct witness must record POW death + rage without 100% permanent NeverSurrender lock");

            mem.Step(100f);
            mem.RecordEnemyMercy();
            float distrust = mem.ComputeSurrenderDistrust();
            Assert(distrust >= 0.35f && distrust < 0.80f,
                $"POW execution witness distrust must reduce chance proportionally, not hard-lock 1.0 (got {distrust:0.00})");

            // Personality-driven surrender chance reduction: Stoic/Fanatic refuse while hopeless unarmed Coward can still surrender!
            var stoicDec = PrisonerModel.EvaluateSurrender(new SurrenderInput
            {
                Morale = 10f, Suppression = 0.70f, InjurySeverity = 0.4f,
                OutOfAmmo = false, Unarmed = false, NearbyArmedAllies = 0,
                NearbyVisibleEnemies = 2, NearestEnemyDist = 8f,
                DirectDemandShouted = true, AimedAtByEnemy = true,
                Archetype = BotArchetype.Stoic,
                WitnessedPowExecution = mem.WitnessedPowExecution,
                DistrustPenalty = distrust,
                MercyTrustBonus = mem.ComputeMercyTrustBonus()
            });
            var hopelessCowardDec = PrisonerModel.EvaluateSurrender(new SurrenderInput
            {
                Morale = 2f, Suppression = 0.95f, InjurySeverity = 0.7f,
                OutOfAmmo = true, Unarmed = true, NearbyArmedAllies = 0,
                NearbyVisibleEnemies = 3, NearestEnemyDist = 4f,
                DirectDemandShouted = true, AimedAtByEnemy = true,
                Archetype = BotArchetype.Coward,
                WitnessedPowExecution = mem.WitnessedPowExecution,
                DistrustPenalty = distrust,
                MercyTrustBonus = mem.ComputeMercyTrustBonus()
            });
            Assert(!stoicDec.ShouldSurrender && hopelessCowardDec.ShouldSurrender,
                $"Stoic witness should refuse while hopeless unarmed Coward can still surrender (stoic={stoicDec.ShouldSurrender}/{stoicDec.SurrenderScore:0.00}, coward={hopelessCowardDec.ShouldSurrender}/{hopelessCowardDec.SurrenderScore:0.00})");
            Assert(PrisonerModel.ComputeWitnessExecutionMultiplier(BotArchetype.Fanatic) < PrisonerModel.ComputeWitnessExecutionMultiplier(BotArchetype.Disciplined)
                && PrisonerModel.ComputeWitnessExecutionMultiplier(BotArchetype.Disciplined) < PrisonerModel.ComputeWitnessExecutionMultiplier(BotArchetype.Coward),
                "Witness POW execution penalty must differentiate across personalities");
        }

        private static void TestEnemyMercyBoostsSurrenderTrust()
        {
            var mem = new WitnessMemory();
            mem.RecordEnemyMercy();
            mem.RecordEnemyMercy();
            float bonus = mem.ComputeMercyTrustBonus();
            Assert(bonus >= 0.30f, $"Mercy should boost surrender trust (got {bonus:0.00})");

            var baseDec = PrisonerModel.EvaluateSurrender(new SurrenderInput
            {
                Morale = 30f, Suppression = 0.4f, NearbyArmedAllies = 0,
                NearbyVisibleEnemies = 1, NearestEnemyDist = 10f, AimedAtByEnemy = true
            });
            var mercyDec = PrisonerModel.EvaluateSurrender(new SurrenderInput
            {
                Morale = 30f, Suppression = 0.4f, NearbyArmedAllies = 0,
                NearbyVisibleEnemies = 1, NearestEnemyDist = 10f, AimedAtByEnemy = true,
                MercyTrustBonus = bonus
            });
            Assert(mercyDec.SurrenderScore > baseDec.SurrenderScore + 0.25f, "Enemy mercy should measurably increase surrender willingness");
        }

        private static void TestNeckWoundDetectionAndPulsingBleed()
        {
            // Geometry detection tests matching RagdollBody proportions
            Assert(NeckWoundModel.IsNeckHit(isHeadZone: true, headLocalY: -0.08f, isChestZone: false, chestLocalY: 0f), "Lower Head / throat must detect neck hit");
            Assert(!NeckWoundModel.IsNeckHit(isHeadZone: true, headLocalY: 0.04f, isChestZone: false, chestLocalY: 0f), "Upper Head / skull is NOT a neck hit");
            Assert(NeckWoundModel.IsNeckHit(isHeadZone: false, headLocalY: 0f, isChestZone: true, chestLocalY: 0.19f), "Upper Chest / Neck capsule must detect neck hit");
            Assert(!NeckWoundModel.IsNeckHit(isHeadZone: false, headLocalY: 0f, isChestZone: true, chestLocalY: 0.0f), "Mid Chest is NOT a neck hit");

            var neck = new NeckWoundModel();
            neck.Inflict(1.0f);
            // Systole (heartPhase = 0.25 -> sin = +1) vs Diastole (heartPhase = 0.75 -> sin = -1)
            var sys = neck.Step(0.1f, heartPhase: 0.25f, bloodPressure01: 0.9f, consciousness01: 0.9f, isDead: false);
            var dia = neck.Step(0.1f, heartPhase: 0.75f, bloodPressure01: 0.9f, consciousness01: 0.9f, isDead: false);
            Assert(sys.Active && sys.ClutchingNeck && !sys.CollapsedToKnees, "Conscious neck-wounded soldier must immediately clutch throat with both hands");
            Assert(sys.PulseIntensity01 > 0.8f && dia.PulseIntensity01 < 0.05f && sys.BleedMlPerSec > dia.BleedMlPerSec * 2f,
                $"Carotid bleed must pulse strongly on systole ({sys.PulseIntensity01:0.00}, {sys.BleedMlPerSec:0}ml/s) vs diastole ({dia.PulseIntensity01:0.00}, {dia.BleedMlPerSec:0}ml/s)");

            // After ~2s of bleeding -> collapses to knees while still clutching neck
            NeckWoundSnapshot later = default;
            for (int i = 0; i < 20; i++) later = neck.Step(0.1f, 0.25f, 0.65f, 0.60f, false);
            Assert(later.ClutchingNeck && later.CollapsedToKnees, "Neck-wounded soldier should drop to knees while clutching throat");

            // Medic stabilization stops neck bleed
            neck.Stabilize();
            var healed = neck.Step(0.1f, 0.25f, 0.9f, 0.9f, false);
            Assert(!healed.Active && !healed.ClutchingNeck, "Bandaging must stabilize neck wound");
        }

    }
}
