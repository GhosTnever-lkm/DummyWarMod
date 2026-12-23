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
        // ---------------- MEDICAL ----------------

        private static void TestMedicalArterialBleedAndTourniquet()
        {
            var untreated = new MedicalModel();
            var treated = new MedicalModel();
            untreated.InflictWound(WoundZoneKind.Leg, 1.2f, arterial: true, venous: false);
            treated.InflictWound(WoundZoneKind.Leg, 1.2f, arterial: true, venous: false);

            treated.ApplyTourniquet();
            treated.ApplyBandage();

            MedicalSnapshot sUnt = default, sTr = default;
            for (int i = 0; i < 1200; i++) // 120s
            {
                sUnt = untreated.Step(0.1f, exposedToEnemy: false, inCover: true);
                sTr = treated.Step(0.1f, exposedToEnemy: false, inCover: true);
            }
            Assert(sUnt.Status == EvacStatus.Deceased, $"Untreated arterial bleed should be fatal, bloodLost={sUnt.BloodLostMl:0}");
            Assert(sTr.Status != EvacStatus.Deceased && sTr.BloodLostMl < 500f, $"Tourniquet+bandage must save soldier, bloodLost={sTr.BloodLostMl:0}");
        }

        private static void TestMedicalLegFractureAndCasevac()
        {
            var med = new MedicalModel();
            WoundType wt = med.InflictWound(WoundZoneKind.Leg, 1.4f, arterial: false, venous: true);
            var snap = med.Step(0.5f, exposedToEnemy: true, inCover: false);
            Assert(snap.HasLegFracture, $"Heavy leg shot should fracture leg (type={wt}, legDmg={snap.LegDamage:0.00})");
            Assert(snap.MobilityMultiplier < 0.65f, $"Leg fracture must impair mobility ({snap.MobilityMultiplier:0.00})");
            Assert(snap.Status == EvacStatus.NeedsCasevacDrag, $"Exposed leg-fractured soldier needs CASEVAC drag, got {snap.Status}");
        }

        private static void TestMedicalTriagePriority()
        {
            var minor = new MedicalModel();
            minor.InflictWound(WoundZoneKind.Arm, 0.4f, false, false);
            var severe = new MedicalModel();
            severe.InflictWound(WoundZoneKind.Chest, 1.1f, arterial: true, venous: false);

            var sMin = minor.Step(1f, false, true);
            var sSev = severe.Step(1f, true, false);
            Assert(sSev.TriagePriority > sMin.TriagePriority + 50f,
                $"Arterial+chest triage ({sSev.TriagePriority:0}) must beat minor wound ({sMin.TriagePriority:0})");
        }

        private static void TestMedicalMedicStabilization()
        {
            var med = new MedicalModel();
            med.InflictWound(WoundZoneKind.Chest, 1.0f, true, false);
            for (int i = 0; i < 200; i++) med.Step(0.1f, false, true);
            float beforeLoss = med.BloodLostMl;
            med.ApplyMedicTreatment(800f);
            var snap = med.Step(0.1f, false, true);
            Assert(snap.Stabilized && snap.BleedRateMlPerSec < 0.01f && snap.BloodLostMl < beforeLoss,
                "Medic treatment must stop bleeding and restore fluids");
        }

        // ---------------- PRISONERS ----------------

        private static void TestPrisonerRefusesWithAllies()
        {
            var res = PrisonerModel.EvaluateSurrender(new SurrenderInput
            {
                Morale = 75f, Suppression = 0.2f, NearbyArmedAllies = 3,
                NearbyVisibleEnemies = 2, NearestEnemyDist = 14f
            });
            Assert(!res.ShouldSurrender, "Healthy soldier with 3 armed allies must not surrender");
        }

        private static void TestPrisonerSurrendersWhenBroken()
        {
            var res = PrisonerModel.EvaluateSurrender(new SurrenderInput
            {
                Morale = 10f, Suppression = 0.8f, OutOfAmmo = true,
                NearbyArmedAllies = 0, NearbyVisibleEnemies = 2, NearestEnemyDist = 9f, AimedAtByEnemy = true
            });
            Assert(res.ShouldSurrender && res.SurrenderScore >= 1f, $"Broken isolated soldier should surrender (score={res.SurrenderScore:0.00})");
        }

        private static void TestPrisonerDirectDemand()
        {
            var withoutDemand = PrisonerModel.EvaluateSurrender(new SurrenderInput
            {
                Morale = 28f, Suppression = 0.45f, NearbyArmedAllies = 0,
                NearbyVisibleEnemies = 1, NearestEnemyDist = 8f, AimedAtByEnemy = true, DirectDemandShouted = false
            });
            var withDemand = PrisonerModel.EvaluateSurrender(new SurrenderInput
            {
                Morale = 28f, Suppression = 0.45f, NearbyArmedAllies = 0,
                NearbyVisibleEnemies = 1, NearestEnemyDist = 8f, AimedAtByEnemy = true, DirectDemandShouted = true
            });
            Assert(withDemand.SurrenderScore > withoutDemand.SurrenderScore + 0.4f && withDemand.ShouldSurrender,
                "Player surrender shout must push shaken isolated enemy to surrender");
        }

        private static void TestPrisonerEscapeAndCommands()
        {
            Assert(!PrisonerModel.ShouldRejoinFriendlies(captorAlive: true, captorDist: 4f, nearbyEnemiesWithin30m: 1, nearbyArmedAlliesWithin15m: 2, unguardedSeconds: 20f),
                "Escorted prisoner must stay compliant while guard is right there");
            Assert(PrisonerModel.ShouldRejoinFriendlies(captorAlive: false, captorDist: 99f, nearbyEnemiesWithin30m: 0, nearbyArmedAlliesWithin15m: 2, unguardedSeconds: 10f),
                "Abandoned prisoner with rescued allies nearby should rejoin");
            Assert(PrisonerModel.NextPlayerCommand(PrisonerCommand.None) == PrisonerCommand.FollowEscort, "First POW cmd should be FollowEscort");
            Assert(PrisonerModel.NextPlayerCommand(PrisonerCommand.FollowEscort) == PrisonerCommand.KneelDown, "Second POW cmd should be KneelDown");
            Assert(PrisonerModel.NextPlayerCommand(PrisonerCommand.KneelDown) == PrisonerCommand.LieProne, "Third POW cmd should be LieProne");
            Assert(PrisonerModel.NextPlayerCommand(PrisonerCommand.LieProne) == PrisonerCommand.HoldHere, "Fourth POW cmd should be HoldHere");
            Assert(PrisonerModel.NextPlayerCommand(PrisonerCommand.HoldHere) == PrisonerCommand.MarchToRearPowPoint, "Fifth POW cmd should be MarchToRearPowPoint");
            Assert(!string.IsNullOrEmpty(PrisonerModel.CommandLabelRu(PrisonerCommand.KneelDown))
                && !string.IsNullOrEmpty(PrisonerModel.CommandLabelRu(PrisonerCommand.LieProne))
                && !string.IsNullOrEmpty(PrisonerModel.CommandLabelRu(PrisonerCommand.Released)), "All POW command labels must be localized");
        }

    }
}
