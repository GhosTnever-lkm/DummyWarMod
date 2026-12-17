using System;
using System.Collections.Generic;
using System.IO;
using DummyWarMod.Simulation;

namespace DummyWarMod.Tests
{
    internal static partial class Program
    {
        private static void TestRadialInteractionV2ContextsPagesLocalizationAndFlick()
        {
            // 1. Angle-weighted target scoring: center-aimed enemy at 15m must beat off-axis enemy at 5m (18 deg)!
            float centeredFar = RadialInteractionModel.ScoreTargetCandidate(2.0f, 15.0f, isPrisoner: false);
            float offAxisNear = RadialInteractionModel.ScoreTargetCandidate(18.0f, 5.0f, isPrisoner: false);
            Assert(centeredFar < offAxisNear,
                $"Centered target at 15m ({centeredFar:0.00}) must outrank 18deg off-center target at 5m ({offAxisNear:0.00})");

            // Prisoner priority tie-breaker when equidistant & same angle
            float powScore = RadialInteractionModel.ScoreTargetCandidate(4f, 6f, isPrisoner: true);
            float enemyScore = RadialInteractionModel.ScoreTargetCandidate(4f, 6f, isPrisoner: false);
            Assert(powScore < enemyScore, "Prisoner should have slight priority over hostile at identical angle/dist");

            // 2. All 7 contexts (including Door) + Page 1 & Page 2 + RU & EN localization
            RadialContextKind[] allKinds =
            {
                RadialContextKind.Prisoner, RadialContextKind.ArmedEnemy, RadialContextKind.Ally,
                RadialContextKind.Door, RadialContextKind.Vehicle, RadialContextKind.GroundWeapon,
                RadialContextKind.Environment
            };
            var reachedEnvActions = new HashSet<RadialActionId>();
            var reachedPowActions = new HashSet<RadialActionId>();
            var reachedAllyActions = new HashSet<RadialActionId>();

            foreach (var k in allKinds)
            {
                string badgeRu = RadialInteractionModel.ContextBadge(k, RadialLanguage.Ru);
                string badgeEn = RadialInteractionModel.ContextBadge(k, RadialLanguage.En);
                Assert(!string.IsNullOrEmpty(badgeRu) && !string.IsNullOrEmpty(badgeEn) && badgeRu != badgeEn,
                    $"Context {k} must have distinct RU ('{badgeRu}') & EN ('{badgeEn}') badges");

                int pages = RadialInteractionModel.GetPageCount(k);
                Assert(pages >= 1 && pages <= 2, $"Context {k} page count out of range: {pages}");
                for (int p = 0; p < pages; p++)
                {
                    var stRu = new RadialContextState
                    {
                        Kind = k, PageIndex = p, Language = RadialLanguage.Ru,
                        TargetWounded = true, TargetArmed = true, PlayerArmed = true,
                        PlayerHasAmmo = true, HasFlashbang = true, CanScavengeAmmo = true,
                        NearbyPrisonerCount = 3
                    };
                    var stEn = stRu;
                    stEn.Language = RadialLanguage.En;

                    var secRu = RadialInteractionModel.BuildSectors(in stRu);
                    var secEn = RadialInteractionModel.BuildSectors(in stEn);
                    Assert(secRu.Count >= 4 && secRu.Count <= 6, $"Context {k} p{p} expected 4..6 sectors, got {secRu.Count}");
                    Assert(secRu.Count == secEn.Count, $"RU/EN sector count mismatch on {k} p{p}");
                    for (int i = 0; i < secRu.Count; i++)
                    {
                        Assert(secRu[i].ActionId == secEn[i].ActionId, $"RU/EN ActionId mismatch at {k} p{p} idx {i}");
                        Assert(!string.IsNullOrEmpty(secRu[i].Label) && !string.IsNullOrEmpty(secEn[i].Label),
                            $"Missing label at {k} p{p} idx {i}");
                        if (k == RadialContextKind.Environment) reachedEnvActions.Add(secRu[i].ActionId);
                        if (k == RadialContextKind.Prisoner) reachedPowActions.Add(secRu[i].ActionId);
                        if (k == RadialContextKind.Ally) reachedAllyActions.Add(secRu[i].ActionId);
                    }
                }
            }

            // 3. Previously unreachable Environment actions + Blind Shout + Ping MUST all be reachable across pages 1-2!
            Assert(reachedEnvActions.Contains(RadialActionId.EnvBlindShoutSurrender), "Environment must expose EnvBlindShoutSurrender");
            Assert(reachedEnvActions.Contains(RadialActionId.CommonPingTarget), "Environment must expose CommonPingTarget");
            Assert(reachedEnvActions.Contains(RadialActionId.EnvBreachDoor), "Environment Page 2 must expose EnvBreachDoor");
            Assert(reachedEnvActions.Contains(RadialActionId.EnvRadioFlare), "Environment Page 2 must expose EnvRadioFlare");
            Assert(reachedEnvActions.Contains(RadialActionId.EnvDropWeapon), "Environment Page 2 must expose EnvDropWeapon");
            Assert(reachedEnvActions.Contains(RadialActionId.EnvCycleWeather), "Environment Page 2 must expose EnvCycleWeather");

            // Prisoner actions: Interrogate, BindHands, Bandage, Group commands, Release
            Assert(reachedPowActions.Contains(RadialActionId.PowInterrogate), "Prisoner must expose PowInterrogate");
            Assert(reachedPowActions.Contains(RadialActionId.PowBindHands), "Prisoner must expose PowBindHands");
            Assert(reachedPowActions.Contains(RadialActionId.PowBandage), "Prisoner must expose PowBandage");
            Assert(reachedPowActions.Contains(RadialActionId.PowGroupAllKneel), "Prisoner Page 2 must expose PowGroupAllKneel");
            Assert(reachedPowActions.Contains(RadialActionId.PowGroupAllFollow), "Prisoner Page 2 must expose PowGroupAllFollow");

            // Ally Page 1 (individual) & Page 2 (squad)
            Assert(reachedAllyActions.Contains(RadialActionId.AllyUnitFollow) && reachedAllyActions.Contains(RadialActionId.AllyUnitHold),
                "Ally Page 1 must expose individual unit orders");
            Assert(reachedAllyActions.Contains(RadialActionId.AllyFollow) && reachedAllyActions.Contains(RadialActionId.AllyFlank),
                "Ally Page 2 must expose whole-squad orders");

            // 4. Stable Flashbang muscle-memory position: index 5 (left) on BOTH ArmedEnemy and Door!
            var enemySt = new RadialContextState { Kind = RadialContextKind.ArmedEnemy, HasFlashbang = true };
            var doorSt = new RadialContextState { Kind = RadialContextKind.Door, HasFlashbang = true };
            var enemySectors = RadialInteractionModel.BuildSectors(in enemySt);
            var doorSectors = RadialInteractionModel.BuildSectors(in doorSt);
            Assert(enemySectors.Count == 6 && enemySectors[5].ActionId == RadialActionId.EnemyThrowFlash,
                "ArmedEnemy Flashbang must stay pinned at slot 5 (left)");
            Assert(doorSectors.Count == 6 && doorSectors[5].ActionId == RadialActionId.EnemyThrowFlash,
                "Door Flashbang must stay pinned at slot 5 (left)");

            // 5. Surrender Dialogue submenu has all 4 options + Back
            var subSt = new RadialContextState
            {
                Kind = RadialContextKind.ArmedEnemy, Submenu = RadialSubmenuKind.SurrenderDialogue,
                TargetArmed = true, PlayerArmed = true, PlayerHasAmmo = true
            };
            var subSectors = RadialInteractionModel.BuildSectors(in subSt);
            Assert(subSectors.Count == 5
                && subSectors[0].ActionId == RadialActionId.EnemyDemandSurrender
                && subSectors[1].ActionId == RadialActionId.SurrenderDropWeapon
                && subSectors[2].ActionId == RadialActionId.SurrenderWarningShot
                && subSectors[3].ActionId == RadialActionId.SurrenderPromiseMercy
                && subSectors[4].ActionId == RadialActionId.SubmenuBack,
                "SurrenderDialogue submenu must expose all 4 surrender lines + Back");

            // 6. Flick gesture, custom quick-tap override, and Hold-Confirm guard on PowRelease!
            Assert(RadialInteractionModel.ShouldTreatAsFlick(0.14f, 0f, 80f), "Fast swipe within 0.24s must count as flick");
            Assert(!RadialInteractionModel.ShouldTreatAsFlick(0.35f, 0f, 80f), "Slow hold must not count as flick");

            var flickRes = RadialInteractionModel.EvaluateReleaseAction(
                holdDurationSec: 0.14f, cursorX: 0f, cursorY: 85f, totalMovePx: 85f,
                activeSectors: enemySectors, contextKind: RadialContextKind.ArmedEnemy);
            Assert(flickRes.WasFlick && flickRes.ActionId == RadialActionId.EnemyOpenSurrenderSubmenu,
                $"Upward flick on ArmedEnemy must pick slot 0 as flick, got {flickRes.ActionId} (flick={flickRes.WasFlick})");

            var customQt = RadialInteractionModel.ParseActionIdOrDefault("CommonPingTarget", RadialActionId.EnvBlindShoutSurrender);
            Assert(customQt == RadialActionId.CommonPingTarget, "ParseActionIdOrDefault must parse valid RadialActionId");
            var qtRes = RadialInteractionModel.EvaluateReleaseAction(
                holdDurationSec: 0.10f, cursorX: 0f, cursorY: 0f, totalMovePx: 4f,
                activeSectors: enemySectors, contextKind: RadialContextKind.ArmedEnemy,
                configuredQuickTap: RadialActionId.CommonPingTarget);
            Assert(qtRes.WasQuickTap && qtRes.ActionId == RadialActionId.CommonPingTarget,
                "Configured quick-tap override must win over default quick-tap");

            // PowRelease on Prisoner Page 2 (slot 5) MUST require hold confirmation and block accidental flick/release!
            var powP2 = new RadialContextState { Kind = RadialContextKind.Prisoner, PageIndex = 1 };
            var powP2Sectors = RadialInteractionModel.BuildSectors(in powP2);
            Assert(powP2Sectors[5].ActionId == RadialActionId.PowRelease && powP2Sectors[5].RequiresHoldConfirm
                && powP2Sectors[5].HoldDurationSec >= 0.8f,
                "PowRelease must require >= 0.8s hold confirmation");
            // Cursor pointing at slot 5 (300 deg = -X, +Y)
            RadialInteractionModel.ComputeSectorPosition(5, 6, 90f, out float relX, out float relY);
            var blockedRelease = RadialInteractionModel.EvaluateReleaseAction(
                0.15f, relX, relY, 90f, powP2Sectors, RadialContextKind.Prisoner);
            Assert(blockedRelease.ActionId == RadialActionId.None,
                $"Accidental release/flick over PowRelease MUST NOT release prisoner! Got {blockedRelease.ActionId}");
        }

        private static void TestPrisonerDialogueInterrogationAndBindingV2()
        {
            // 1. PowAction enum covers all 11 actions cleanly without magic numbers
            Assert(Enum.GetValues(typeof(PowAction)).Length >= 11, "PowAction enum must include all 11 prisoner commands");

            // 2. Surrender Dialogue 4-line differentiation
            var fanaticTraits = BotPersonalityModel.GenerateTraits(1001, false, false);
            fanaticTraits.Archetype = BotArchetype.Fanatic;
            var rookieTraits = BotPersonalityModel.GenerateTraits(1002, false, false);
            rookieTraits.Archetype = BotArchetype.Rookie;

            var std1 = PrisonerModel.EvaluateDemandDialogue(SurrenderDemandKind.Standard, true, true, in rookieTraits, 1);
            var std2 = PrisonerModel.EvaluateDemandDialogue(SurrenderDemandKind.Standard, true, true, in rookieTraits, 2);
            var std3 = PrisonerModel.EvaluateDemandDialogue(SurrenderDemandKind.Standard, true, true, in rookieTraits, 3);
            Assert(std1.EscalationLevel == 1 && std2.EscalationLevel == 2 && std3.EscalationLevel == 3,
                "Standard demand must escalate smoothly 1 -> 2 -> 3");

            var dropFanatic = PrisonerModel.EvaluateDemandDialogue(SurrenderDemandKind.DropWeapon, true, true, in fanaticTraits, 1);
            var warnShot = PrisonerModel.EvaluateDemandDialogue(SurrenderDemandKind.WarningShot, true, false, in rookieTraits, 1);
            var mercy = PrisonerModel.EvaluateDemandDialogue(SurrenderDemandKind.PromiseMercy, true, true, in rookieTraits, 1);

            Assert(dropFanatic.DemandWeight > std1.DemandWeight && dropFanatic.SnapFireRisk01 > 0.20f,
                "DropWeapon vs armed aiming Fanatic must be stronger but carry snap-fire risk");
            Assert(warnShot.DemandWeight > dropFanatic.DemandWeight && warnShot.NoiseAlertRadiusM >= 50f && warnShot.EscalationLevel == 3,
                "WarningShot must maximize pressure and broadcast loud >=50m alert");
            Assert(mercy.MercyTrustBonus >= 0.15f && mercy.PerfidyChanceReduction01 >= 0.40f && mercy.SnapFireRisk01 == 0f,
                "PromiseMercy must build trust, sharply reduce perfidy risk, and carry zero snap-fire risk");

            // 3. Interrogation value: unbound Fanatic refuses; bound/treated POW reveals more enemies for longer!
            var fanRefuse = PrisonerModel.EvaluateInterrogation(false, false, handsBound: false, completelyDisarmed: false, BotArchetype.Fanatic, 0f);
            Assert(!fanRefuse.Succeeded && fanRefuse.MaxEnemiesRevealed == 0,
                "Unbound untreated Fanatic with zero trust should refuse interrogation");

            var fanBound = PrisonerModel.EvaluateInterrogation(false, false, handsBound: true, completelyDisarmed: true, BotArchetype.Fanatic, 0f);
            Assert(fanBound.Succeeded && fanBound.MaxEnemiesRevealed >= 2,
                "Binding hands must make Fanatic yield interrogation intel");

            var rawRookie = PrisonerModel.EvaluateInterrogation(true, treatedByCaptor: false, handsBound: false, completelyDisarmed: false, BotArchetype.Rookie, 0f);
            var treatedRookie = PrisonerModel.EvaluateInterrogation(true, treatedByCaptor: true, handsBound: true, completelyDisarmed: true, BotArchetype.Rookie, 0.20f);
            Assert(treatedRookie.Succeeded && treatedRookie.MaxEnemiesRevealed > rawRookie.MaxEnemiesRevealed
                && treatedRookie.RevealDurationSec > rawRookie.RevealDurationSec,
                $"Bandaging & binding wounded POW must yield higher intel ({treatedRookie.MaxEnemiesRevealed}/{treatedRookie.RevealDurationSec}s vs {rawRookie.MaxEnemiesRevealed}/{rawRookie.RevealDurationSec}s)");

            // 4. HandsBound strictly prevents fake-surrender ambush AND self-liberation!
            var ambushBound = new PerfidyAmbushInput
            {
                FakeDurationSec = 15f,
                CaptorAlive = false,
                CaptorDist = 4f,
                CaptorAimAngleAwayDeg = 170f,
                HasConcealedWeapon = true,
                DroppedWeaponWithin5m = true,
                CompletelyDisarmed = false,
                HandsBound = true
            };
            Assert(!PrisonerModel.ShouldTriggerFakeSurrenderAmbush(in ambushBound),
                "Bound prisoner must NEVER trigger fake-surrender ambush even if captor dies!");

            var libBound = new PrisonerLiberationInput
            {
                CaptorAlive = false,
                CaptorDist = 25f,
                ActiveGuardsWithin10mWithLos = 0,
                CloseEnemiesWithin16m = 0,
                NearbyArmedAlliesWithin24m = 3,
                UnguardedSeconds = 20f,
                HasLooseWeaponWithin10m = true,
                InjurySeverity = 0.05f,
                HandsBound = true,
                Archetype = BotArchetype.Aggressive
            };
            var libRes = PrisonerModel.EvaluatePrisonerLiberation(in libBound);
            Assert(!libRes.ShouldLiberate, "HandsBound prisoner must NEVER self-liberate!");
        }

        private static void TestVoiceExpansionEscalationLookupAndPitchV2()
        {
            // 1. 3-tier Y surrender escalation resolution
            Assert(VoiceDirectorModel.ResolveSurrenderDemandCategory(1) == VoiceCategory.PowDemandSurrenderSoft, "Level 1 -> Soft");
            Assert(VoiceDirectorModel.ResolveSurrenderDemandCategory(2) == VoiceCategory.PowDemandSurrenderFirm, "Level 2 -> Firm");
            Assert(VoiceDirectorModel.ResolveSurrenderDemandCategory(3) == VoiceCategory.PowDemandSurrenderHarsh, "Level 3 -> Harsh");
            Assert(VoiceDirectorModel.ResolveSurrenderDemandCategory(7) == VoiceCategory.PowDemandSurrenderHarsh, "Level 7 -> Harsh");

            // 2. Context-aware WAV lookup chain ordering (specific -> generic fallback)
            var chain = new List<string>(10);
            VoiceDirectorModel.BuildVariantLookupChain(
                VoiceCategory.PainHit, SpeakerGenderAge.AdultMale, BotArchetype.Rookie,
                teamId: 1, woundTier: WoundSeverityTier.Heavy, outKeys: chain);
            Assert(chain.Count >= 5
                && chain[0] == "PainHit_bravo_rookie_heavy"
                && chain.Contains("PainHit_heavy")
                && chain.Contains("PainHit_rookie")
                && chain.Contains("PainHit_bravo")
                && chain[chain.Count - 1] == "PainHit",
                $"PainHit lookup chain malformed: {string.Join(" -> ", chain)}");

            VoiceDirectorModel.BuildVariantLookupChain(
                VoiceCategory.PowDemandSurrenderFirm, SpeakerGenderAge.AdultMale, BotArchetype.Disciplined,
                teamId: 0, woundTier: WoundSeverityTier.Normal, outKeys: chain);
            Assert(chain.Count == 3 && chain[0] == "PowDemandSurrenderFirm" && chain[1] == "PowDemandSurrender_L2" && chain[2] == "PowDemandSurrender",
                $"Escalation lookup chain malformed: {string.Join(" -> ", chain)}");

            VoiceDirectorModel.BuildVariantLookupChain(
                VoiceCategory.CivilianPanic, SpeakerGenderAge.Child, BotArchetype.Cautious,
                teamId: 2, woundTier: WoundSeverityTier.Normal, outKeys: chain);
            Assert(chain.Count == 2 && chain[0] == "CivilianPanic_c" && chain[1] == "CivilianPanic_m",
                $"Civilian lookup chain malformed: {string.Join(" -> ", chain)}");

            // 3. Per-speaker recognizable pitch spread (±7% + archetype + team differentiation)
            float minPitch = 99f, maxPitch = 0f;
            for (int sid = 1; sid <= 40; sid++)
            {
                float p = VoiceDirectorModel.ComputeSpeakerVoicePitch(sid * 17, SpeakerGenderAge.AdultMale, BotArchetype.Disciplined, VoiceTeamRelation.Unknown);
                Assert(p >= 0.83f && p <= 1.15f, $"Speaker pitch out of bounds: {p}");
                if (p < minPitch) minPitch = p;
                if (p > maxPitch) maxPitch = p;
            }
            Assert(maxPitch - minPitch >= 0.08f, $"Expected recognizable speaker pitch spread >= 0.08, got {maxPitch - minPitch:0.000}");

            float pFriendly = VoiceDirectorModel.ComputeSpeakerVoicePitch(42, SpeakerGenderAge.AdultMale, BotArchetype.Disciplined, VoiceTeamRelation.Friendly);
            float pEnemy = VoiceDirectorModel.ComputeSpeakerVoicePitch(42, SpeakerGenderAge.AdultMale, BotArchetype.Disciplined, VoiceTeamRelation.Enemy);
            Assert(pFriendly > pEnemy, $"Friendly voice pitch ({pFriendly:0.000}) must be brighter than Enemy ({pEnemy:0.000})");

            float pStoic = VoiceDirectorModel.ComputeSpeakerVoicePitch(42, SpeakerGenderAge.AdultMale, BotArchetype.Stoic, VoiceTeamRelation.Unknown);
            float pCoward = VoiceDirectorModel.ComputeSpeakerVoicePitch(42, SpeakerGenderAge.AdultMale, BotArchetype.Coward, VoiceTeamRelation.Unknown);
            Assert(pCoward > pStoic, $"Coward voice pitch ({pCoward:0.000}) must be higher than Stoic ({pStoic:0.000})");

            // 4. All 16 new VoiceCategories are accepted by VoiceDirectorModel & wired with sane priorities/radio eligibility
            VoiceCategory[] newCats =
            {
                VoiceCategory.PowDemandSurrenderSoft, VoiceCategory.PowDemandSurrenderFirm, VoiceCategory.PowDemandSurrenderHarsh,
                VoiceCategory.KillConfirm, VoiceCategory.AllyDownCall, VoiceCategory.CqbRoomClear,
                VoiceCategory.SquadOrderAck, VoiceCategory.FlashbangOut, VoiceCategory.ThreatSniper,
                VoiceCategory.ThreatDrone, VoiceCategory.ThreatMortar, VoiceCategory.LowAmmo,
                VoiceCategory.CoveringRetreat, VoiceCategory.MedicThanks, VoiceCategory.PowInterrogated,
                VoiceCategory.PowBoundReaction
            };
            var dir = new VoiceDirectorModel();
            for (int i = 0; i < newCats.Length; i++)
            {
                VoiceCategory c = newCats[i];
                Assert(VoiceDirectorModel.GetPriority(c) >= 40, $"Category {c} priority too low");
                Assert(VoiceDirectorModel.GetEstimatedDuration(c) >= 0.8f, $"Category {c} duration too short");
                var req = new VoiceRequest
                {
                    SpeakerId = 5000 + i,
                    Category = c,
                    NowSec = 10f + i * 20f,
                    DistanceToListener = 8f,
                    VariantCount = 4,
                    Seed = 100 + i,
                    IsDead = false,
                    IsUnconscious = false
                };
                var dec = dir.TryRequest(in req);
                Assert(dec.Approved && dec.EffectiveCategory == c,
                    $"New voice category {c} was rejected by VoiceDirectorModel: {dec.RejectReason}");
            }

            Assert(VoiceDirectorModel.IsFriendlyRadioEligible(VoiceCategory.SquadOrderAck), "SquadOrderAck must be radio-eligible");
            Assert(VoiceDirectorModel.IsFriendlyRadioEligible(VoiceCategory.KillConfirm), "KillConfirm must be radio-eligible");
            Assert(VoiceDirectorModel.IsFriendlyRadioEligible(VoiceCategory.ThreatSniper), "ThreatSniper must be radio-eligible");
            Assert(VoiceDirectorModel.IsFriendlyRadioEligible(VoiceCategory.ThreatDrone), "ThreatDrone must be radio-eligible");
            Assert(VoiceDirectorModel.IsFriendlyRadioEligible(VoiceCategory.ThreatMortar), "ThreatMortar must be radio-eligible");
            Assert(VoiceDirectorModel.IsFriendlyRadioEligible(VoiceCategory.CqbRoomClear), "CqbRoomClear must be radio-eligible");
        }

        private static void TestRadialAndVoiceRuntimeWiringInvariants()
        {
            string modDir = FindModSourceDirectory();
            string uiDir = Path.Combine(modDir, "UI");
            string radialSrc = ReadCombinedMatchingFiles(uiDir, "ContextualRadialMenu*.cs");
            string powSrc = File.ReadAllText(Path.Combine(modDir, "Tactics", "TacticalCombatManager.Prisoners.cs"));
            string sqSrc = File.ReadAllText(Path.Combine(modDir, "Tactics", "TacticalCombatManager.SquadCoord.cs"));
            string voiceSrc = File.ReadAllText(Path.Combine(modDir, "Audio", "VoiceSoundManager.cs"));
            string guideSrc = File.ReadAllText(Path.Combine(uiDir, "TacticalFieldGuideUI.cs"));
            string pauseSrc = File.ReadAllText(Path.Combine(uiDir, "MainMenuCleanupPatches.cs"));
            string testLabSrc = File.ReadAllText(Path.Combine(modDir, "TestLab", "TestLabRunner.cs"));

            // Verify ContextualRadialMenu partial split (4 focused partial files, each < 700 lines)
            string[] radialFiles = Directory.GetFiles(uiDir, "ContextualRadialMenu*.cs", SearchOption.TopDirectoryOnly);
            Assert(radialFiles.Length == 4, $"Expected 4 ContextualRadialMenu partial files, found {radialFiles.Length}");
            for (int i = 0; i < radialFiles.Length; i++)
            {
                int lines = File.ReadAllLines(radialFiles[i]).Length;
                Assert(lines > 200 && lines < 700, $"Partial file {Path.GetFileName(radialFiles[i])} should stay concise (<700 lines), got {lines}");
            }

            // Radial LOS, ScrollWheel target switching, 1..6 hotkeys, Door context, Ping wiring, HoldConfirm
            Assert(radialSrc.Contains("HasClearLineOfSight") && radialSrc.Contains("ScoreTargetCandidate"),
                "ContextualRadialMenu must enforce LOS + angle-weighted scoring");
            Assert(radialSrc.Contains("Mouse ScrollWheel") && radialSrc.Contains("KeyCode.Alpha1") && radialSrc.Contains("KeyCode.Alpha6"),
                "ContextualRadialMenu must support ScrollWheel target/page switching and 1..6 hotkeys");
            Assert(radialSrc.Contains("RadialContextKind.Door") && radialSrc.Contains("TacticalPingSystem.Instance"),
                "ContextualRadialMenu must wire Door context and 3D TacticalPingSystem");
            Assert(radialSrc.Contains("RequiresHoldConfirm") && radialSrc.Contains("holdConfirmElapsed"),
                "ContextualRadialMenu must enforce hold confirmation for dangerous actions like PowRelease");

            // Prisoner interrogation feeds ATAK minimap + SquadIntelModel; strongly-typed PowAction enum
            Assert(powSrc.Contains("AddInterrogationIntel") && powSrc.Contains("ReceiveSquadCallout"),
                "Interrogation must feed both ATAK TacticalMinimapSystem and SquadIntelModel");
            Assert(powSrc.Contains("ExecutePowAction(CombatBrain target, PowAction action)")
                && powSrc.Contains("TryBlindShoutSurrenderFromPlayer"),
                "TacticalCombatManager.Prisoners must expose typed PowAction & blind shout through walls");

            // Individual unit orders + SquadOrderAck voice + 3D world marker
            Assert(sqSrc.Contains("IssuePlayerUnitOrder") && sqSrc.Contains("VoiceCategory.SquadOrderAck") && sqSrc.Contains("PlacePingAtWorld"),
                "SquadCoord must expose individual unit orders with SquadOrderAck voice and 3D marker");

            // Voice lazy loading + true LRU cache + variant lookup chain + per-speaker pitch
            Assert(voiceSrc.Contains("VoiceLazyLoad") && voiceSrc.Contains("EnsureBankDecoded")
                && voiceSrc.Contains("VoiceBankLruCacheModel")
                && voiceSrc.Contains("BuildVariantLookupChain") && voiceSrc.Contains("ComputeSpeakerVoicePitch"),
                "VoiceSoundManager must wire lazy WAV decoding with VoiceBankLruCacheModel, lookup chains, and ±7% speaker pitch");

            // Onboarding, Pause Menu Field Guide, CQB drill, >50ms frame spike profiler & pow_flow live scenario
            Assert(guideSrc.Contains("RadialOnboardingShown") && guideSrc.Contains("StartCqbTrainingDrill")
                && pauseSrc.Contains("DW_PauseFieldGuideBtn"),
                "TacticalFieldGuideUI must wire first-run tip, CQB drill, and Pause Menu button");
            Assert(testLabSrc.Contains("RunLivePowFlowAudit") && testLabSrc.Contains("[FRAME_SPIKE]")
                && testLabSrc.Contains("ComputeIntentDiversityMetrics"),
                "TestLabRunner must wire live pow_flow chain, >50ms frame spike profiler, and Utility AI diversity metrics");
        }

        private static void TestVoiceLruBudgetBalanceProposalsAndTrainingDrill()
        {
            // 1. VoiceBankLruCacheModel: simulate growth to 650+ WAV clips (~210 MB total) inside a 96 MB budget!
            var lru = new VoiceBankLruCacheModel(96L * 1024L * 1024L);
            const long mb = 1024L * 1024L;
            lru.RegisterLoaded("PainHit", 6 * mb, pinnedHot: true);
            lru.RegisterLoaded("SquadContactCallout", 6 * mb, pinnedHot: true);

            var evictedAll = new List<string>();
            var victims = new List<string>(8);
            string currentlyPlaying = "Bank_02";

            // Stream 40 banks of 5.5 MB each (220 MB total > 2x 96 MB budget!)
            for (int b = 0; b < 40; b++)
            {
                string key = $"Bank_{b:00}";
                long incoming = 5500L * 1024L;
                lru.SelectEvictionVictims(key, incoming, k => string.Equals(k, currentlyPlaying, StringComparison.OrdinalIgnoreCase), victims);
                for (int v = 0; v < victims.Count; v++)
                {
                    Assert(!string.Equals(victims[v], "PainHit", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(victims[v], "SquadContactCallout", StringComparison.OrdinalIgnoreCase),
                        "Pinned hot banks must NEVER be evicted");
                    Assert(!string.Equals(victims[v], currentlyPlaying, StringComparison.OrdinalIgnoreCase),
                        "Actively playing bank must NEVER be evicted mid-playback");
                    lru.Remove(victims[v]);
                    evictedAll.Add(victims[v]);
                }
                lru.RegisterLoaded(key, incoming, pinnedHot: false);
                if (b == 5) lru.Touch("Bank_00"); // Touch Bank_00 so Bank_01 becomes older than Bank_00!
                Assert(lru.TotalDecodedBytes <= lru.BudgetBytes,
                    $"LRU cache exceeded 96 MB budget at bank {b}: {lru.TotalDecodedBytes / mb} MB");
            }
            Assert(lru.EvictionCount >= 22, $"Expected >= 22 LRU evictions across 220 MB stream, got {lru.EvictionCount}");
            Assert(evictedAll[0] == "Bank_01", $"Expected touched Bank_00 to survive past older Bank_01; first evicted was {evictedAll[0]}");

            // 2. BP-003: Heavy blunt pistol calibers (.45 ACP & .50 AE) vs 9x39 AP (AS Val / VSS) & rifles
            Assert(LethalityModel.IsHeavyBluntPistolProjectile(0.0149f, 275f), ".45 ACP (14.9g @ 275m/s) must classify as blunt pistol");
            Assert(LethalityModel.IsHeavyBluntPistolProjectile(0.0194f, 470f), ".50 AE (19.4g @ 470m/s) must classify as blunt pistol");
            Assert(!LethalityModel.IsHeavyBluntPistolProjectile(0.0162f, 295f), "9x39 SP-6 AS Val (16.2g @ 295m/s) must stay AP rifle");
            Assert(!LethalityModel.IsHeavyBluntPistolProjectile(0.0168f, 295f), "9x39 SP-5 VSS (16.8g @ 295m/s) must stay AP rifle");
            Assert(!LethalityModel.IsHeavyBluntPistolProjectile(0.0096f, 830f), "7.62x54R SVD must NOT classify as blunt pistol");
            Assert(!LethalityModel.IsHeavyBluntPistolProjectile(0.0162f, 860f), ".338 Lapua must NOT classify as blunt pistol");

            // .45 ACP (E=1.48) on intact helmet & plate: stopped like pistol, NOT piercing like 5.56!
            var acpHelm = LethalityModel.EvaluateArmor(false, true, false, true, 0, 1.48f, 0.95f, 0.5f, isBluntHeavyPistol: true, priorHelmetHits: 0);
            Assert(acpHelm.Outcome == ArmorOutcome.DeflectedByHelmet && acpHelm.HelmetDamageAdded == 1,
                $".45 ACP must deflect off intact helmet with wear=1, got {acpHelm.Outcome}");
            var acpPlate3 = LethalityModel.EvaluateArmor(true, false, true, false, priorPlateHits: 2, 1.48f, 0.95f, 0.5f, isBluntHeavyPistol: true);
            Assert(acpPlate3.Outcome == ArmorOutcome.StoppedByPlate, ".45 ACP must NOT shatter rifle plate on 3rd hit like 5.56");

            // .50 AE Deagle (E=3.29): stopped by intact helmet on Hit 1 with heavy concussion (wear=2), pierces on Hit 2!
            var deagleHelm1 = LethalityModel.EvaluateArmor(false, true, false, true, 0, 3.29f, 0.95f, 0.5f, isBluntHeavyPistol: true, priorHelmetHits: 0);
            var deagleHelm2 = LethalityModel.EvaluateArmor(false, true, false, true, 0, 3.29f, 0.95f, 0.5f, isBluntHeavyPistol: true, priorHelmetHits: deagleHelm1.HelmetDamageAdded);
            Assert(deagleHelm1.Outcome == ArmorOutcome.DeflectedByHelmet && deagleHelm1.HelmetDamageAdded == 2 && deagleHelm1.KnockdownForce,
                "1st .50 AE helmet hit must stop with knockdown & 2 shell wear");
            Assert(deagleHelm2.Outcome == ArmorOutcome.PenetratedHelmet && deagleHelm2.ResidualEnergy > 2.0f,
                "2nd .50 AE hit on cracked helmet must penetrate");

            // 3. BP-005: Helmet degradation & ResidualEnergy (< impactEnergy)
            int hWear = 0;
            for (int h = 0; h < 3; h++)
            {
                var p9 = LethalityModel.EvaluateArmor(false, true, false, true, 0, 1.04f, 0.95f, 0.5f, false, hWear);
                Assert(p9.Outcome == ArmorOutcome.DeflectedByHelmet && p9.HelmetDamageAdded == 1, $"9mm hit #{h + 1} should stop on helmet");
                hWear += p9.HelmetDamageAdded;
            }
            var p9Break = LethalityModel.EvaluateArmor(false, true, false, true, 0, 1.04f, 0.95f, 0.5f, false, hWear);
            Assert(p9Break.Outcome == ArmorOutcome.PenetratedHelmet && p9Break.ResidualEnergy > 0.5f && p9Break.ResidualEnergy < 1.04f,
                $"4th 9mm hit on degraded helmet (wear={hWear}) must penetrate with attenuated ResidualEnergy");

            // 4. Utility AI Shannon diversity & switches/min/bot calculation
            BotPersonalityModel.ComputeIntentDiversityMetrics(
                new[] { 500, 0, 0, 0, 0, 0, 0, 0 }, 0, 10, 60f,
                out float monoDiv, out float monoSw, out string monoTop);
            Assert(monoDiv < 0.001f && monoSw == 0f && monoTop == "Hold:100%", $"Monoculture diversity unexpected: {monoDiv}, {monoTop}");

            BotPersonalityModel.ComputeIntentDiversityMetrics(
                new[] { 180, 130, 140, 80, 70, 95, 25, 10 }, 36, 12, 30f,
                out float richDiv, out float richSw, out string richTop);
            Assert(richDiv >= 0.75f && Math.Abs(richSw - 6.0f) < 0.05f && richTop.StartsWith("Hold:"),
                $"Rich Utility AI diversity unexpected: div={richDiv:0.00} sw={richSw:0.00} top='{richTop}'");

            // 5. Interactive 4-step CQB Training Drill state machine (RU + EN)
            var step = RadialDrillStep.OpenWheelOrPing;
            step = RadialTrainingDrillModel.AdvanceStep(step, true, false, false, false, false);
            Assert(step == RadialDrillStep.DemandSurrender, "Step 1 -> 2 failed");
            step = RadialTrainingDrillModel.AdvanceStep(step, true, true, false, false, false);
            Assert(step == RadialDrillStep.DisarmAndBind, "Step 2 -> 3 failed");
            step = RadialTrainingDrillModel.AdvanceStep(step, true, true, true, false, false);
            Assert(step == RadialDrillStep.DisarmAndBind, "Step 3 must wait for BOTH Disarm and BindHands");
            step = RadialTrainingDrillModel.AdvanceStep(step, true, true, true, true, false);
            Assert(step == RadialDrillStep.InterrogatePow, "Step 3 -> 4 failed");
            step = RadialTrainingDrillModel.AdvanceStep(step, true, true, true, true, true);
            Assert(step == RadialDrillStep.Completed, "Step 4 -> Completed failed");
            Assert(!string.IsNullOrEmpty(RadialTrainingDrillModel.GetStepInstruction(RadialDrillStep.DemandSurrender, RadialLanguage.Ru))
                && !string.IsNullOrEmpty(RadialTrainingDrillModel.GetStepInstruction(RadialDrillStep.DemandSurrender, RadialLanguage.En)),
                "Training drill RU/EN instructions must be non-empty");
        }
    }
}
