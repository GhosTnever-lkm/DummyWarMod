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
        // ---------------- SUPPRESSION ----------------

        private static void TestSuppressionBuildupAndPinning()
        {
            var sup = new SuppressionModel();
            for (int i = 0; i < 4; i++)
                sup.AddNearMiss(0.8f, 0.004f, 880f, inCover: false, morale01: 0.7f);

            var snap = sup.Step(0.1f, inCover: false, commanderNearby: false, morale01: 0.7f);
            Assert(snap.Level >= 0.72f, $"Expected heavy suppression >=0.72, got {snap.Level:0.00}");
            Assert(snap.Posture == SuppressionPosture.PinnedProne, $"Expected PinnedProne, got {snap.Posture}");
            Assert(snap.AccuracyPenaltyDeg > 2.5f, $"Expected high aim penalty, got {snap.AccuracyPenaltyDeg:0.00}");
            Assert(snap.WantsImmediateCover, "Exposed pinned soldier must want cover");
        }

        private static void TestSuppressionCoverAndCommander()
        {
            var open = new SuppressionModel();
            var covered = new SuppressionModel();
            float gOpen = open.AddNearMiss(1.5f, 0.004f, 880f, inCover: false, morale01: 0.8f);
            float gCov = covered.AddNearMiss(1.5f, 0.004f, 880f, inCover: true, morale01: 0.8f);
            Assert(gCov < gOpen * 0.75f, $"Cover should reduce suppression gain ({gCov:0.00} vs {gOpen:0.00})");

            // Now bring both to high suppression and verify faster decay in cover + near commander
            open.AddCombatShock(0.95f);
            covered.AddCombatShock(0.95f);
            for (int i = 0; i < 25; i++) // 2.5s
            {
                open.Step(0.1f, inCover: false, commanderNearby: false, morale01: 0.8f);
                covered.Step(0.1f, inCover: true, commanderNearby: true, morale01: 0.8f);
            }
            Assert(covered.Level < open.Level - 0.12f, $"Covered soldier with commander should recover faster ({covered.Level:0.00} vs {open.Level:0.00})");
            for (int i = 0; i < 40; i++)
                covered.Step(0.1f, inCover: true, commanderNearby: true, morale01: 0.8f);
            Assert(covered.Level < 0.05f, $"Expected near-zero suppression after safe cover recovery, got {covered.Level:0.00}");
        }

        private static void TestSuppressionExplosion()
        {
            var sup = new SuppressionModel();
            float gain = sup.AddExplosion(6f, 1.0f, inCover: false);
            var snap = sup.Step(0.05f, inCover: false, commanderNearby: false, morale01: 0.8f);
            Assert(gain > 0.65f && snap.Posture == SuppressionPosture.PinnedProne,
                $"Nearby blast should pin soldier (gain={gain:0.00}, posture={snap.Posture})");
        }

        // ---------------- MORALE ----------------

        private static void TestMoraleCascadeToPanic()
        {
            var m = new MoraleModel(80f, bravery: 0.55f);
            m.OnAllyKilledNearby(5f, wasCommander: true);
            m.OnAllyKilledNearby(8f, wasCommander: false);
            m.OnWounded(0.6f);
            m.OnExplosionShock(0.8f);
            var ctx = new MoraleContext
            {
                Suppression = 0.85f,
                InjurySeverity = 0.5f,
                NearbyAliveAllies = 0,
                NearbyVisibleEnemies = 4,
                InCover = false,
                CommanderAliveNearby = false,
                IsFlanked = true,
                SquadAverageMorale = 25f
            };
            MoraleSnapshot snap = default;
            for (int i = 0; i < 30; i++) snap = m.Step(0.1f, in ctx);

            Assert(snap.State == MoraleState.Panicked, $"Expected Panicked, got {snap.State} ({snap.Morale:0.0})");
            Assert(snap.ShouldRetreat && snap.CombatIneffective, "Panicked unit must retreat & lose combat effectiveness");
        }

        private static void TestMoraleRally()
        {
            var m = new MoraleModel(38f, bravery: 0.7f);
            var ctx = new MoraleContext
            {
                Suppression = 0.05f,
                InjurySeverity = 0f,
                NearbyAliveAllies = 4,
                NearbyVisibleEnemies = 1,
                InCover = true,
                CommanderAliveNearby = true,
                SquadAverageMorale = 80f
            };
            MoraleSnapshot snap = default;
            for (int i = 0; i < 80; i++) snap = m.Step(0.1f, in ctx);
            Assert(snap.State == MoraleState.Steady, $"Expected rally to Steady, got {snap.State} ({snap.Morale:0.0})");
        }

        private static void TestMoraleFlankedAndOutnumbered()
        {
            var mFront = new MoraleModel(75f, 0.6f);
            var mFlank = new MoraleModel(75f, 0.6f);
            var c1 = new MoraleContext { Suppression = 0.4f, NearbyAliveAllies = 2, NearbyVisibleEnemies = 2, InCover = true, SquadAverageMorale = 70f };
            var c2 = new MoraleContext { Suppression = 0.4f, NearbyAliveAllies = 0, NearbyVisibleEnemies = 4, InCover = false, IsFlanked = true, SquadAverageMorale = 70f };
            for (int i = 0; i < 30; i++) { mFront.Step(0.1f, in c1); mFlank.Step(0.1f, in c2); }
            Assert(mFlank.Morale < mFront.Morale - 25f, $"Flanked/outnumbered morale ({mFlank.Morale:0.0}) must drop far below front ({mFront.Morale:0.0})");
        }

    }
}
