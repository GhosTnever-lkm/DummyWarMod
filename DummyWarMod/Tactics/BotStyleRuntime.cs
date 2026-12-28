using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Simulation;
using HarmonyLib;
using UnityEngine;

namespace DummyWarMod.Tactics
{
    /// <summary>Gives every bot his own hand: the game's behaviour settings, identical for all by default, are scaled by his style.</summary>
    public sealed class BotStyleRuntime
    {
        private static readonly AccessTools.FieldRef<CombatBrain, bool> flankerRef = FlankerRef();

        private static AccessTools.FieldRef<CombatBrain, bool> FlankerRef()
        {
            System.Reflection.FieldInfo f = AccessTools.Field(typeof(CombatBrain), "flanker");
            return f != null && f.FieldType == typeof(bool) ? AccessTools.FieldRefAccess<CombatBrain, bool>(f) : null;
        }

        public readonly BotStyle Style;
        private readonly int seed;
        private bool flankerSet;
        private float nextApply;
        private float nextListen, listenUntil, glanceSide;

        // A value is rescaled only when somebody else (difficulty, weather, mission) has set a new base.
        private struct Scaled
        {
            private float applied;
            private bool known;

            public float Apply(float current, float factor)
            {
                if (known && Mathf.Abs(current - applied) < 0.0005f) return current;
                applied = current * factor;
                known = true;
                return applied;
            }
        }

        private Scaled accuracy, reaction, settle, pauseMin, pauseMax, peekMin, peekMax, engage, shift, search, space;

        public BotStyleRuntime(int seed, in BotTraits traits)
        {
            this.seed = seed;
            Style = BotStyleModel.Create(seed, in traits);
        }

        public void Apply(CombatBrain b)
        {
            if (b == null || b.PlayerControlled || Time.time < nextApply) return;
            nextApply = Time.time + 1f + (seed & 15) * 0.02f;
            b.Accuracy = accuracy.Apply(b.Accuracy, Style.Spread);
            b.ReactionTime = reaction.Apply(b.ReactionTime, Style.Reaction);
            b.AimSettle = settle.Apply(b.AimSettle, Style.AimSettle);
            b.BurstPause = new Vector2(pauseMin.Apply(b.BurstPause.x, Style.BurstPause), pauseMax.Apply(b.BurstPause.y, Style.BurstPause));
            b.PeekEvery = new Vector2(peekMin.Apply(b.PeekEvery.x, Style.Peek), peekMax.Apply(b.PeekEvery.y, Style.Peek));
            b.EngageRange = engage.Apply(b.EngageRange, Style.EngageRange);
            b.ShiftAfter = shift.Apply(b.ShiftAfter, Style.StayInCover);
            b.SearchTime = search.Apply(b.SearchTime, Style.SearchTime);
            b.PersonalSpace = space.Apply(b.PersonalSpace, Style.Space);
            if (!flankerSet && flankerRef != null)
            {
                flankerSet = true;
                flankerRef(b) = UnityEngine.Random.value < Style.FlankChance;
            }
        }

        /// <summary>Movement habits on top of whatever the brain ordered. contact: an enemy is seen or fire is coming in.</summary>
        public void Shape(CombatBrain b, ref CombatOrders orders, bool contact)
        {
            if (orders.Move) orders.Speed *= Style.Pace;
            if (!orders.Prone && Style.Stoop > 0f) orders.Crouch = Mathf.Max(orders.Crouch, Mathf.Clamp01(orders.Crouch * 0.6f + Style.Stoop));
            else if (!orders.Prone && orders.Move && !contact) orders.Crouch = Mathf.Max(0f, orders.Crouch + Style.Stoop);

            float now = Time.time;
            if (contact || Style.ListenEverySec <= 0f || b.Storming || !orders.Move)
            {
                if (contact) listenUntil = 0f;
                nextListen = Mathf.Max(nextListen, now + Style.ListenEverySec * 0.5f);
                return;
            }
            if (now >= nextListen)
            {
                nextListen = now + Style.ListenForSec + Style.ListenEverySec * UnityEngine.Random.Range(0.7f, 1.4f);
                listenUntil = now + Style.ListenForSec * UnityEngine.Random.Range(0.7f, 1.3f);
                glanceSide = UnityEngine.Random.value < 0.5f ? -1f : 1f;
            }
            if (now >= listenUntil) return;

            // Halt gently, crouch a little, glance within natural head/neck limits (<= 22 deg, below StepFeet 28 deg foot-pivot threshold!)
            Vector3 here = TacticalCombatManager.SafePos(b);
            Vector3 ahead = orders.MoveTo - here;
            ahead.y = 0f;
            if (ahead.sqrMagnitude < 0.04f) return;
            float safeGlance = Mathf.Min(Style.GlanceDeg, 22f);
            float t01 = Mathf.Clamp01(1f - (listenUntil - now) / Mathf.Max(0.4f, Style.ListenForSec));
            float sweep = Mathf.Sin(t01 * 3.1415927f) * safeGlance * glanceSide;
            orders.Move = false;
            orders.Crouch = Mathf.Max(orders.Crouch, 0.30f + Mathf.Max(0f, Style.Stoop));
            orders.Face = true;
            orders.FaceTo = here + Quaternion.Euler(0f, sweep, 0f) * ahead.normalized * 8f;
        }

        [HarmonyPatch(typeof(CombatBrain), "Advance")]
        [HarmonyPriority(Priority.Last)]
        private static class Patch_Advance { private static void Postfix(CombatBrain __instance, ref CombatOrders orders) => Run(__instance, ref orders); }

        [HarmonyPatch(typeof(CombatBrain), "Fight")]
        [HarmonyPriority(Priority.Last)]
        private static class Patch_Fight { private static void Postfix(CombatBrain __instance, ref CombatOrders orders) => Run(__instance, ref orders); }

        private static void Run(CombatBrain b, ref CombatOrders orders)
        {
            if (b == null || b.PlayerControlled || !ModConfig.EnableTacticalCoordination.Value) return;
            SoldierTacticalState st = TacticalCombatManager.Instance != null ? TacticalCombatManager.Instance.GetState(b) : null;
            if (st == null || st.StyleRuntime == null || st.LastMorale.State == MoraleState.Panicked || st.HasActivePlayerOrder) return;
            bool contact = b.EnemyVisible || b.Suppression > 0.12f || b.Current == CombatBrain.Mode.Fight;
            st.StyleRuntime.Shape(b, ref orders, contact);
        }
    }
}
