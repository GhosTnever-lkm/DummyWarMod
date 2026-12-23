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
        // ---------------- FAST HEADLESS DETERMINISTIC MULTI-MINUTE SIM ----------------

        private sealed class SimSoldier
        {
            public int Id;
            public int SlotIndex;
            public int Team;
            public SimVec3 Pos;
            public FireteamRole Role;
            public BotTraits Traits;
            public SuppressionModel Sup = new SuppressionModel();
            public MoraleModel Morale;
            public MedicalModel Med = new MedicalModel();
            public bool Surrendered;
            public int Ammo = 30;
            public int SpareMags = 6;
            public int OrdersCompleted;
        }

        private static (int aliveA, int aliveB, int surrendered, int pinned, int treated, int respawns, int checksum) RunHeadlessBattle(
            int perSide, int seed, float simSeconds, bool allowWaveReinforcements = false)
        {
            var rng = new SimRng(seed);
            var units = new List<SimSoldier>(perSide * 2);
            var grid = new SpatialGrid<SimSoldier>(16f);
            var scratch = new List<SimSoldier>(32);

            // Generate symmetric paired spawn offsets & initial stats so neither team gets RNG-order or Id%3 cover bias!
            for (int i = 0; i < perSide; i++)
            {
                float xA = rng.Range(-45f, 45f);
                float zDepthA = rng.Range(45f, 70f);
                float initMorA = rng.Range(74f, 92f);
                float compA = rng.Range(0.45f, 0.85f);

                float xB = rng.Range(-45f, 45f);
                float zDepthB = rng.Range(45f, 70f);
                float initMorB = rng.Range(74f, 92f);
                float compB = rng.Range(0.45f, 0.85f);

                var role = TacticalCoordinatorModel.AssignRole(i, perSide, i % 6 == 5, i % 6 == 0);
                units.Add(new SimSoldier
                {
                    Id = i,
                    SlotIndex = i,
                    Team = 0,
                    Pos = new SimVec3(xA, 0f, -zDepthA),
                    Role = role,
                    Traits = BotPersonalityModel.GenerateTraits(seed ^ (i * 7919 + 17), i % 6 == 0, i % 6 == 5),
                    Morale = new MoraleModel(initMorA, compA)
                });
                units.Add(new SimSoldier
                {
                    Id = 1000 + i,
                    SlotIndex = i,
                    Team = 1,
                    Pos = new SimVec3(xB, 0f, zDepthB),
                    Role = role,
                    Traits = BotPersonalityModel.GenerateTraits(seed ^ (i * 7919 + 104729), i % 6 == 0, i % 6 == 5),
                    Morale = new MoraleModel(initMorB, compB)
                });
            }

            float dt = 0.25f;
            int steps = (int)(simSeconds / dt);
            int pinnedEvents = 0;
            int treatedEvents = 0;
            int respawnEvents = 0;

            for (int s = 0; s < steps; s++)
            {
                float elapsedSec = (s + 1) * dt;
                grid.Clear();

                float morSum0 = 0f, morSum1 = 0f;
                int aliveCnt0 = 0, aliveCnt1 = 0;

                for (int i = 0; i < units.Count; i++)
                {
                    var u = units[i];
                    if (!u.Med.IsDead)
                    {
                        grid.Insert(u, u.Pos.X, u.Pos.Z);
                        if (!u.Surrendered)
                        {
                            if (u.Team == 0) { morSum0 += u.Morale.Morale; aliveCnt0++; }
                            else { morSum1 += u.Morale.Morale; aliveCnt1++; }
                        }
                    }
                }

                // In continuous 20-30 min endurance mode (like CaptureMode waves), reinforce depleted squads every 15s
                if (allowWaveReinforcements && (s % 60 == 0) && s > 0)
                {
                    for (int t = 0; t < 2; t++)
                    {
                        int activeOnTeam = t == 0 ? aliveCnt0 : aliveCnt1;
                        if (activeOnTeam < perSide / 2)
                        {
                            for (int k = 0; k < perSide && activeOnTeam < (perSide * 3) / 4; k++)
                            {
                                SimSoldier slot = units[k * 2 + t];
                                if (slot.Med.IsDead || slot.Surrendered)
                                {
                                    slot.Med = new MedicalModel();
                                    slot.Sup = new SuppressionModel();
                                    slot.Morale = new MoraleModel(rng.Range(76f, 92f), rng.Range(0.45f, 0.85f));
                                    slot.Surrendered = false;
                                    slot.Ammo = 30;
                                    slot.SpareMags = 6;
                                    slot.Pos = new SimVec3(rng.Range(-45f, 45f), 0f, t == 0 ? rng.Range(-70f, -50f) : rng.Range(50f, 70f));
                                    grid.Insert(slot, slot.Pos.X, slot.Pos.Z);
                                    activeOnTeam++;
                                    respawnEvents++;
                                }
                            }
                        }
                    }
                }

                float squadAvgMorale0 = aliveCnt0 > 0 ? (morSum0 / aliveCnt0) : 50f;
                float squadAvgMorale1 = aliveCnt1 > 0 ? (morSum1 / aliveCnt1) : 50f;

                // Interleave Team 0 and Team 1 execution order and alternate parity every tick & slot
                // so NEITHER team ever receives systematic first-mover suppression/fire priority!
                for (int k = 0; k < perSide; k++)
                {
                    bool team0First = ((s + k) & 1) == 0;
                    for (int pass = 0; pass < 2; pass++)
                    {
                        int teamOffset = (pass == 0) ? (team0First ? 0 : 1) : (team0First ? 1 : 0);
                        SimSoldier u = units[k * 2 + teamOffset];
                        if (u.Med.IsDead || u.Surrendered) continue;

                        grid.QueryRadius(u.Pos.X, u.Pos.Z, 40f, scratch);
                        int allies = 0, enemies = 0;
                        bool commanderNearby = false;
                        SimSoldier nearestEnemy = null;
                        float nearestDist = float.MaxValue;
                        SimSoldier woundedAlly = null;

                        for (int j = 0; j < scratch.Count; j++)
                        {
                            SimSoldier o = scratch[j];
                            if (o == u || o.Med.IsDead || o.Surrendered) continue;
                            float d = SimVec3.FlatDistance(u.Pos, o.Pos);
                            if (o.Team == u.Team)
                            {
                                if (d <= 25f)
                                {
                                    allies++;
                                    if (o.SlotIndex % 6 == 0) commanderNearby = true;
                                }
                                if (u.Role == FireteamRole.SupportMedic && o.Med.BloodLostMl > 350f && !o.Med.Stabilized && woundedAlly == null)
                                    woundedAlly = o;
                            }
                            else
                            {
                                if (d <= 30f) enemies++;
                                if (d < nearestDist) { nearestDist = d; nearestEnemy = o; }
                            }
                        }

                        // Symmetric role-independent cover check using SlotIndex instead of team-offset Id!
                        bool inCover = (u.SlotIndex % 3 == 0);
                        var medSnap = u.Med.Step(dt, exposedToEnemy: !inCover && enemies > 0, inCover: inCover);
                        if (u.Med.IsDead) continue;

                        var supSnap = u.Sup.Step(dt, inCover, commanderNearby, u.Morale.Morale * 0.01f);
                        if (supSnap.Posture == SuppressionPosture.PinnedProne) pinnedEvents++;

                        bool trulyOutOfAmmo = u.Ammo <= 0 && u.SpareMags <= 0;
                        var morSnap = u.Morale.Step(dt, new MoraleContext
                        {
                            Suppression = supSnap.Level,
                            InjurySeverity = medSnap.Shock,
                            NearbyAliveAllies = allies,
                            NearbyVisibleEnemies = enemies,
                            InCover = inCover,
                            CommanderAliveNearby = commanderNearby,
                            OutOfAmmo = trulyOutOfAmmo,
                            SquadAverageMorale = u.Team == 0 ? squadAvgMorale0 : squadAvgMorale1
                        });

                        // Check surrender with realistic MatchElapsedSec, personality Archetype, and close threat check
                        if (morSnap.State == MoraleState.Panicked && nearestEnemy != null && nearestDist < 24f)
                        {
                            var sur = PrisonerModel.EvaluateSurrender(new SurrenderInput
                            {
                                Morale = morSnap.Morale,
                                Suppression = supSnap.Level,
                                InjurySeverity = medSnap.Shock,
                                OutOfAmmo = trulyOutOfAmmo,
                                NearbyArmedAllies = allies,
                                NearbyVisibleEnemies = enemies,
                                NearestEnemyDist = nearestDist,
                                AimedAtByEnemy = nearestDist < 14f,
                                MatchElapsedSec = elapsedSec,
                                CommanderRallyActive = commanderNearby && elapsedSec < 90f,
                                Archetype = u.Traits.Archetype
                            });
                            if (sur.ShouldSurrender) { u.Surrendered = true; continue; }
                        }

                        // Medic treats nearby casualty
                        if (woundedAlly != null && SimVec3.FlatDistance(u.Pos, woundedAlly.Pos) < 4f)
                        {
                            woundedAlly.Med.ApplyMedicTreatment(600f);
                            treatedEvents++;
                            u.OrdersCompleted++;
                            continue;
                        }

                        // Movement toward flank/objective or retreat
                        SimVec3 goal = woundedAlly != null ? woundedAlly.Pos : (u.Team == 0 ? new SimVec3(0f, 0f, 15f) : new SimVec3(0f, 0f, -15f));
                        if (morSnap.ShouldRetreat && nearestEnemy != null)
                        {
                            goal = u.Pos + (u.Pos - nearestEnemy.Pos).FlatNormalized() * 12f;
                        }
                        else if (u.Role == FireteamRole.FlankLeft || u.Role == FireteamRole.FlankRight)
                        {
                            goal = TacticalCoordinatorModel.ComputeFlankWaypoint(u.Pos, goal, u.Role, 20f);
                        }

                        SimVec3 toGoal = (goal - u.Pos).Flat();
                        if (toGoal.Magnitude > 2f)
                        {
                            float speed = 3.2f * medSnap.MobilityMultiplier * supSnap.SpeedMultiplier;
                            u.Pos = u.Pos + toGoal.Normalized() * (speed * dt);
                        }
                        else
                        {
                            u.OrdersCompleted++;
                        }

                        // Fire at nearest enemy
                        if (nearestEnemy != null && nearestDist < 42f && !morSnap.CombatIneffective && u.Ammo > 0 && rng.NextFloat() < 0.22f)
                        {
                            u.Ammo--;
                            nearestEnemy.Sup.AddNearMiss(rng.Range(0.5f, 3.5f), 0.004f, 840f, inCover: nearestEnemy.SlotIndex % 3 == 0, morale01: nearestEnemy.Morale.Morale * 0.01f);
                            float hitChance = SimMath.Clamp(0.22f - nearestDist * 0.003f - supSnap.Level * 0.14f - (nearestEnemy.SlotIndex % 3 == 0 ? 0.05f : 0f), 0.02f, 0.24f);
                            if (rng.NextFloat() < hitChance)
                            {
                                var zone = (WoundZoneKind)rng.RangeInt(0, 5);
                                nearestEnemy.Med.InflictWound(zone, rng.Range(0.45f, 1.25f), arterial: rng.NextFloat() < 0.22f, venous: rng.NextFloat() < 0.35f);
                                nearestEnemy.Morale.OnWounded(0.35f);
                            }
                        }
                        else if (u.Ammo <= 0 && u.SpareMags > 0 && rng.NextFloat() < 0.35f)
                        {
                            u.SpareMags--;
                            u.Ammo = 30;
                        }
                    }
                }
            }

            int a = 0, b = 0, surr = 0, checksum = 17;
            foreach (var u in units)
            {
                if (u.Surrendered) surr++;
                else if (!u.Med.IsDead) { if (u.Team == 0) a++; else b++; }
                Assert(!float.IsNaN(u.Pos.X) && !float.IsNaN(u.Pos.Z) && !float.IsNaN(u.Morale.Morale), "NaN detected in simulation state!");
                checksum = unchecked(checksum * 31 + (int)(u.Pos.X * 10f) + (int)(u.Pos.Z * 10f) + (int)u.Morale.Morale + (u.Med.IsDead ? 7 : 0));
            }
            return (a, b, surr, pinnedEvents, treatedEvents, respawnEvents, checksum);
        }

        private static void TestDeterministicHeadlessBattles()
        {
            RunHeadlessBattle(4, seed: 1, simSeconds: 2f); // Warmup JIT before timing
            Stopwatch sw = Stopwatch.StartNew();
            var r10a = RunHeadlessBattle(10, seed: 1337, simSeconds: 300f); // 5-minute 10v10
            var r10b = RunHeadlessBattle(10, seed: 1337, simSeconds: 300f); // exact replay!
            var r50 = RunHeadlessBattle(50, seed: 2026, simSeconds: 300f);  // 5-minute 50v50
            var r100 = RunHeadlessBattle(100, seed: 9001, simSeconds: 300f);// 5-minute 100v100
            sw.Stop();

            Assert(r10a.checksum == r10b.checksum && r10a.aliveA == r10b.aliveA && r10a.aliveB == r10b.aliveB,
                $"Determinism violation! Run1={r10a.checksum} vs Run2={r10b.checksum}");
            Assert(r100.pinned > 100, $"Expected active suppression pinning in 100v100 (got {r100.pinned})");
            Assert(r100.treated > 0, $"Expected medics treating casualties in 100v100 (got {r100.treated})");
            Assert(r100.surrendered <= 65, $"Expected disciplined surrender count (<=65 of 200), got POW={r100.surrendered}");
            Assert(sw.ElapsedMilliseconds < 4500, $"Four 5-min headless sims should finish <4.5s, took {sw.ElapsedMilliseconds}ms");
            Console.WriteLine($"         [SIM] 4x 5-min battles (10v10x2, 50v50, 100v100) completed in {sw.ElapsedMilliseconds}ms | 100v100: alive={r100.aliveA}v{r100.aliveB}, POW={r100.surrendered}, pinned={r100.pinned}, treated={r100.treated}");
        }

        private static void TestSymmetricBattleBalanceNo75v0Skew()
        {
            int alphaWins = 0, bravoWins = 0, totalAliveA = 0, totalAliveB = 0, totalPow = 0;
            int[] seeds = { 101, 202, 303, 404, 505, 606, 707, 808, 909, 1010, 1111, 1212, 1313, 1414, 1515, 1616, 1717, 1818, 1919, 2020, 2121, 2222, 2323, 2424 };
            for (int i = 0; i < seeds.Length; i++)
            {
                var r = RunHeadlessBattle(100, seeds[i], simSeconds: 240f);
                totalAliveA += r.aliveA;
                totalAliveB += r.aliveB;
                totalPow += r.surrendered;
                if (r.aliveA > r.aliveB) alphaWins++;
                else if (r.aliveB > r.aliveA) bravoWins++;
            }

            Console.WriteLine($"         [BALANCE] 24x 100v100 seeds: AlphaWins={alphaWins}, BravoWins={bravoWins}, TotalAlive={totalAliveA}v{totalAliveB}, AvgPOW={totalPow / seeds.Length}");
            Assert(alphaWins >= 6 && bravoWins >= 6,
                $"Asymmetric team bias detected! AlphaWins={alphaWins}, BravoWins={bravoWins} across 24 seeds");
            float shareA = (float)totalAliveA / Math.Max(1, totalAliveA + totalAliveB);
            Assert(shareA >= 0.30f && shareA <= 0.70f,
                $"Aggregate survivor skew out of bounds: shareA={shareA:0.00} ({totalAliveA}v{totalAliveB})");
        }

        private static void Test30MinuteEnduranceSimulation()
        {
            Stopwatch sw = Stopwatch.StartNew();
            var endA = RunHeadlessBattle(40, seed: 20261208, simSeconds: 1800f, allowWaveReinforcements: true);
            var endB = RunHeadlessBattle(40, seed: 20261208, simSeconds: 1800f, allowWaveReinforcements: true);
            sw.Stop();

            Assert(endA.checksum == endB.checksum, $"30-minute endurance determinism drift: {endA.checksum} vs {endB.checksum}");
            Assert(endA.aliveA > 0 && endA.aliveB > 0, $"Expected active ongoing wave battle at t=30m, got {endA.aliveA}v{endA.aliveB}");
            Assert(endA.treated >= 20, $"Expected sustained medic treatments over 30m battle, got {endA.treated}");
            Assert(endA.respawns >= 20, $"Expected sustained wave reinforcements over 30m battle, got {endA.respawns}");
            Assert(sw.ElapsedMilliseconds < 6500, $"2x 30-min (1800s) endurance runs should finish <6.5s, took {sw.ElapsedMilliseconds}ms");
            Console.WriteLine($"         [ENDURANCE 30m] 2x 1800s (30 min) wave sims finished in {sw.ElapsedMilliseconds}ms | alive={endA.aliveA}v{endA.aliveB}, treated={endA.treated}, waves={endA.respawns}, POW={endA.surrendered}");
        }

        private static void TestMissionCatalogAndAllTenMissions()
        {
            // 1. Catalog integrity: 10 unique missions covering all 6 maps & all 7 objective types
            Assert(MissionCatalog.All.Length == 14, $"Expected 14 tactical missions, got {MissionCatalog.All.Length}");
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var maps = new HashSet<MissionMapKind>();
            var kinds = new HashSet<MissionObjectiveKind>();
            for (int i = 0; i < MissionCatalog.All.Length; i++)
            {
                MissionDefinition m = MissionCatalog.All[i];
                Assert(m != null && !string.IsNullOrEmpty(m.Id) && ids.Add(m.Id), $"Duplicate or empty mission id at {i}");
                Assert(m.Number == i + 1, $"Mission numbering gap at {m.Id}: {m.Number}");
                Assert(!string.IsNullOrEmpty(m.TitleRu) && !string.IsNullOrEmpty(m.MapNameRu) && !string.IsNullOrEmpty(m.ObjectiveShortRu),
                    $"Missing RU text on {m.Id}");
                Assert(m.AllyCount >= 4 && m.EnemyCount >= 4, $"Invalid squad counts on {m.Id}");
                maps.Add(m.MapKind);
                kinds.Add(m.ObjectiveKind);
            }
            Assert(maps.Count == 6, $"All 6 maps must be represented in MissionCatalog (got {maps.Count})");
            Assert(kinds.Count == 7, $"All 7 objective types must be represented in MissionCatalog (got {kinds.Count})");
            Assert(MissionCatalog.GetNext("m14_checkpoint_defense").Id == "m01_house_assault", "GetNext must wrap m14 -> m01");
            Assert(MissionCatalog.LightingLabelRu(0) == "День" && MissionCatalog.LightingLabelRu(1) == "Сумерки" && MissionCatalog.LightingLabelRu(2) == "Ночь",
                "LightingLabelRu labels mismatch");

            // 2. AssaultAndHold (m01_house_assault & m06_hill_redoubt counterattack wave)
            var m01 = MissionCatalog.FindById("m01_house_assault");
            var st = MissionModel.CreateInitialState(m01);
            // Contested zone does not advance
            st = MissionModel.Step(m01, st, new MissionTickInput { Dt = 1.0f, AliveAllies = 6, AliveEnemies = 6, AlliesInPrimaryZone = 2, EnemiesInPrimaryZone = 2 });
            Assert(st.HoldProgressSec == 0f && st.Status == MissionStatus.Active, "Contested zone must not advance hold");
            // Uncontested ally hold reaches Victory
            for (int i = 0; i < 22 && st.Status == MissionStatus.Active; i++)
                st = MissionModel.Step(m01, st, new MissionTickInput { Dt = 1.0f, AliveAllies = 6, AliveEnemies = 4, AlliesInPrimaryZone = 3, EnemiesInPrimaryZone = 0 });
            Assert(st.Status == MissionStatus.Victory && st.PrimaryComplete, $"m01 should reach Victory (status={st.Status})");

            // m06 counterattack wave fires at 45% progress
            var m06 = MissionCatalog.FindById("m06_hill_redoubt");
            var st6 = MissionModel.CreateInitialState(m06);
            bool waveFired = false;
            for (int i = 0; i < 15; i++)
            {
                st6 = MissionModel.Step(m06, st6, new MissionTickInput { Dt = 1.0f, AliveAllies = 10, AliveEnemies = 5, AlliesInPrimaryZone = 4, EnemiesInPrimaryZone = 0 });
                if (st6.SpawnWaveRequested) waveFired = true;
            }
            Assert(waveFired && st6.CurrentWave == 2, "m06_hill_redoubt must spawn counterattack wave 2 at >=45% capture");

            // 3. WaveDefense (m02_house_defense): 3 waves -> Victory; enemy holding zone -> Defeat
            var m02 = MissionCatalog.FindById("m02_house_defense");
            var st2 = MissionModel.CreateInitialState(m02);
            int waveSpawns = 0;
            for (int i = 0; i < 40 && st2.Status == MissionStatus.Active; i++)
            {
                st2 = MissionModel.Step(m02, st2, new MissionTickInput { Dt = 1.0f, AliveAllies = 6, AliveEnemies = 0, AlliesInPrimaryZone = 4, EnemiesInPrimaryZone = 0 });
                if (st2.SpawnWaveRequested) waveSpawns++;
            }
            Assert(st2.Status == MissionStatus.Victory && waveSpawns == 2 && st2.CurrentWave == 3,
                $"m02 WaveDefense must spawn waves 2 & 3 then win (status={st2.Status}, spawns={waveSpawns}, wave={st2.CurrentWave})");

            var st2Fail = MissionModel.CreateInitialState(m02);
            for (int i = 0; i < 30 && st2Fail.Status == MissionStatus.Active; i++)
                st2Fail = MissionModel.Step(m02, st2Fail, new MissionTickInput { Dt = 1.0f, AliveAllies = 3, AliveEnemies = 5, AlliesInPrimaryZone = 0, EnemiesInPrimaryZone = 2 });
            Assert(st2Fail.Status == MissionStatus.Defeat, "WaveDefense must lose when enemies hold defense zone uncontested");

            // 4. HostageRescue (m03_hostage_rescue): excessive losses -> Defeat; clear enemies -> Victory
            var m03 = MissionCatalog.FindById("m03_hostage_rescue");
            var st3Fail = MissionModel.Step(m03, MissionModel.CreateInitialState(m03),
                new MissionTickInput { Dt = 1.0f, AliveAllies = 6, AliveEnemies = 4, AliveHostages = 2, DeadHostages = 2 });
            Assert(st3Fail.Status == MissionStatus.Defeat, "HostageRescue must fail when DeadHostages >= MaxCivilianLosses");

            var st3Win = MissionModel.CreateInitialState(m03);
            for (int i = 0; i < 12 && st3Win.Status == MissionStatus.Active; i++)
                st3Win = MissionModel.Step(m03, st3Win, new MissionTickInput { Dt = 1.0f, AliveAllies = 5, AliveEnemies = 0, AliveHostages = 4, DeadHostages = 0 });
            Assert(st3Win.Status == MissionStatus.Victory, "HostageRescue must win when enemies cleared and hostages saved");

            // 5. HvtElimination (m05_hvt_crossroads): alive POW capture bonus + extraction
            var m05 = MissionCatalog.FindById("m05_hvt_crossroads");
            var st5 = MissionModel.CreateInitialState(m05);
            st5 = MissionModel.Step(m05, st5, new MissionTickInput { Dt = 1.0f, AliveAllies = 6, AliveEnemies = 4, HvtAlive = true, HvtCaptured = true, PlayerInExtractZone = false });
            Assert(st5.PrimaryComplete && st5.HvtCapturedAliveBonus && st5.Status == MissionStatus.Active,
                "Capturing HVT alive must complete primary with bonus and require extraction");
            for (int i = 0; i < 4 && st5.Status == MissionStatus.Active; i++)
                st5 = MissionModel.Step(m05, st5, new MissionTickInput { Dt = 1.0f, AliveAllies = 6, AliveEnemies = 4, HvtAlive = true, HvtCaptured = true, PlayerInExtractZone = true });
            Assert(st5.Status == MissionStatus.Victory && st5.ResultReasonRu.Contains("ЖИВЫМ"),
                "Extracting after HVT capture must yield Victory with alive-capture bonus");

            // 6. DemolitionRaid (m07_depot_sabotage): 1/2 cannot win on extract; 2/2 + extract wins
            var m07 = MissionCatalog.FindById("m07_depot_sabotage");
            var st7 = MissionModel.CreateInitialState(m07);
            for (int i = 0; i < 5; i++)
                st7 = MissionModel.Step(m07, st7, new MissionTickInput { Dt = 1.0f, AliveAllies = 5, AliveEnemies = 4, TargetsDestroyed = 1, PlayerInExtractZone = true });
            Assert(st7.Status == MissionStatus.Active && !st7.PrimaryComplete, "1/2 demolition targets must not allow extraction victory");
            for (int i = 0; i < 4 && st7.Status == MissionStatus.Active; i++)
                st7 = MissionModel.Step(m07, st7, new MissionTickInput { Dt = 1.0f, AliveAllies = 5, AliveEnemies = 4, TargetsDestroyed = 2, PlayerInExtractZone = true });
            Assert(st7.Status == MissionStatus.Victory, "2/2 demolition + extraction must yield Victory");

            // 7. AmbushCasevac (m08_convoy_ambush): VIP wipe -> Defeat; hold perimeter with alive VIPs -> Victory
            var m08 = MissionCatalog.FindById("m08_convoy_ambush");
            var st8Fail = MissionModel.CreateInitialState(m08);
            for (int i = 0; i < 5 && st8Fail.Status == MissionStatus.Active; i++)
                st8Fail = MissionModel.Step(m08, st8Fail, new MissionTickInput { Dt = 1.0f, AliveAllies = 5, AliveEnemies = 6, AliveWoundedVips = 0 });
            Assert(st8Fail.Status == MissionStatus.Defeat, "AmbushCasevac must fail if both wounded VIPs die");

            var st8Win = MissionModel.CreateInitialState(m08);
            for (int i = 0; i < 50 && st8Win.Status == MissionStatus.Active; i++)
                st8Win = MissionModel.Step(m08, st8Win, new MissionTickInput { Dt = 1.0f, AliveAllies = 6, AliveEnemies = 5, AlliesInPrimaryZone = 4, EnemiesInPrimaryZone = 2, AliveWoundedVips = 2, StabilizedVips = 2 });
            Assert(st8Win.Status == MissionStatus.Victory, "AmbushCasevac must win after holding perimeter for 45s");

            // 8. ThreeZoneDomination (m09_industrial_dom) + wipeout + NaN Dt safety
            var m09 = MissionCatalog.FindById("m09_industrial_dom");
            var st9 = MissionModel.CreateInitialState(m09);
            st9 = MissionModel.Step(m09, st9, new MissionTickInput { Dt = float.NaN, AliveAllies = 8, AliveEnemies = 8, Zone0Owner = 0, Zone1Owner = 0, Zone2Owner = 0 });
            Assert(!float.IsNaN(st9.ElapsedSec) && !float.IsNaN(st9.AlphaScore), "NaN Dt must never corrupt mission state");
            for (int i = 0; i < 35 && st9.Status == MissionStatus.Active; i++)
                st9 = MissionModel.Step(m09, st9, new MissionTickInput { Dt = 1.0f, AliveAllies = 8, AliveEnemies = 8, Zone0Owner = 0, Zone1Owner = 0, Zone2Owner = 0 });
            Assert(st9.Status == MissionStatus.Victory && st9.AlphaScore >= 100f, "Holding 3/3 zones must win Domination");

            var st9Lose = MissionModel.CreateInitialState(m09);
            for (int i = 0; i < 35 && st9Lose.Status == MissionStatus.Active; i++)
                st9Lose = MissionModel.Step(m09, st9Lose, new MissionTickInput { Dt = 1.0f, AliveAllies = 8, AliveEnemies = 8, Zone0Owner = 1, Zone1Owner = 1, Zone2Owner = 1 });
            Assert(st9Lose.Status == MissionStatus.Defeat && st9Lose.BravoScore >= 100f, "Bravo holding 3/3 zones must cause Domination Defeat");

            // Universal wipeout check after 3s grace
            var stWipe = MissionModel.CreateInitialState(m01);
            for (int i = 0; i < 4 && stWipe.Status == MissionStatus.Active; i++)
                stWipe = MissionModel.Step(m01, stWipe, new MissionTickInput { Dt = 1.0f, AliveAllies = 0, AliveEnemies = 5 });
            Assert(stWipe.Status == MissionStatus.Defeat, "Allies wipeout after 3s grace must cause Defeat");
        }

    }
}
