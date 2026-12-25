using System.Collections;
using System.Runtime.CompilerServices;
using CombatSandbox.Demo;
using DummyWarMod.Simulation;
using UnityEngine;

namespace DummyWarMod.Tactics.TerminalBallistics
{
    /// <summary>
    /// Ties every flying round and every weapon definition to the real loading it fires.
    /// The game recycles its Round objects, so everything kept here is wiped when a round is taken from the pool.
    /// </summary>
    internal static class RoundSpecs
    {
        internal sealed class RoundInfo
        {
            public BulletSpec Spec;
            public float BaseDrag = -1f;
            public bool Tumbling;
            public int Barriers;
            public int Ricochets;
            public int HotSteps; // flight steps left in which the glancing bullet still glows

            public void Reset()
            {
                Spec = null;
                BaseDrag = -1f;
                Tumbling = false;
                Barriers = 0;
                Ricochets = 0;
                HotSteps = 0;
            }
        }

        private sealed class DefInfo
        {
            public AmmoVariantKind Variant;
            public bool Resolved;
            public BulletSpec Spec;
            public float TableVelocity;
            public float[] Drops;
            public float[] Times;
        }

        private const float TableStep = 25f;
        private const int TableSize = 81;

        private static readonly ConditionalWeakTable<object, RoundInfo> rounds = new ConditionalWeakTable<object, RoundInfo>();
        private static readonly ConditionalWeakTable<WeaponDef, DefInfo> defs = new ConditionalWeakTable<WeaponDef, DefInfo>();

        // The bullet whose segment is being resolved right now (null outside Ballistics.Segment and for fragments).
        internal static BulletSpec ActiveSpec;
        internal static float ActiveSpeed;
        internal static bool ActiveTumbling;
        internal static float ActiveArmorRetained = -1f;

        internal static bool Enabled => ModConfig.EnableBallisticsOverhaul.Value;

        internal static RoundInfo Of(object round) => rounds.GetOrCreateValue(round);

        internal static void OnTaken(object round)
        {
            if (round == null) return;
            if (rounds.TryGetValue(round, out RoundInfo info)) info.Reset();
            BallisticPenetrationPipeline.ReleaseRoundState(round);
        }

        internal static void OnFired(object flying, WeaponDef weapon)
        {
            if (weapon == null || !(flying is IList list) || list.Count == 0) return;
            object round = list[list.Count - 1];
            if (round == null) return;
            Of(round).Spec = ForDef(weapon);
        }

        internal static void SetVariant(WeaponDef def, AmmoVariantKind variant)
        {
            if (def == null) return;
            DefInfo info = defs.GetOrCreateValue(def);
            info.Variant = variant;
            info.Resolved = false;
            info.Drops = null;
            info.Times = null;
        }

        internal static AmmoVariantKind VariantOf(WeaponDef def)
        {
            return def != null && defs.TryGetValue(def, out DefInfo info) ? info.Variant : AmmoVariantKind.FMJ;
        }

        internal static BulletSpec ForDef(WeaponDef def)
        {
            if (def == null) return null;
            DefInfo info = defs.GetOrCreateValue(def);
            if (!info.Resolved)
            {
                info.Spec = BulletSpecModel.Resolve(def.Caliber, def.BulletMass, info.Variant);
                info.Resolved = true;
            }
            return info.Spec;
        }

        private static DefInfo Table(WeaponDef def)
        {
            BulletSpec spec = ForDef(def);
            if (spec == null || !(def.MuzzleVelocity > 30f)) return null;
            DefInfo info = defs.GetOrCreateValue(def);
            if (info.Drops == null || Mathf.Abs(info.TableVelocity - def.MuzzleVelocity) > 0.5f)
            {
                float[] drops = new float[TableSize], times = new float[TableSize];
                BulletSpecModel.Tabulate(spec, def.MuzzleVelocity, TableStep, drops, times);
                info.Drops = drops;
                info.Times = times;
                info.TableVelocity = def.MuzzleVelocity;
            }
            return info;
        }

        internal static bool TryDrop(WeaponDef def, float distance, out float drop)
        {
            drop = 0f;
            DefInfo t = Table(def);
            if (t == null || float.IsNaN(distance)) return false;
            if (distance <= TableStep)
            {
                float f = Mathf.Max(0f, distance) / TableStep;
                drop = t.Drops[1] * f * f;
                return true;
            }
            float x = Mathf.Min(distance / TableStep, TableSize - 1.001f);
            int i = (int)x;
            drop = Mathf.Lerp(t.Drops[i], t.Drops[i + 1], x - i);
            return true;
        }

        internal static bool TryFlightTime(WeaponDef def, float distance, out float time)
        {
            time = 0f;
            DefInfo t = Table(def);
            if (t == null || float.IsNaN(distance)) return false;
            float x = Mathf.Clamp(distance / TableStep, 0f, TableSize - 1.001f);
            int i = (int)x;
            time = Mathf.Lerp(t.Times[i], t.Times[i + 1], x - i);
            return true;
        }

        internal static float TissuePower(object round, float massKg, float speed, bool fragment, bool pellet)
        {
            if (Enabled && !fragment && round != null && rounds.TryGetValue(round, out RoundInfo info) && info.Spec != null)
                return BulletSpecModel.TissuePower(info.Spec, speed, info.Tumbling, pellet);
            return BallisticPenetrationModel.ComputeInitialPenetrationPower(massKg, speed, fragment, pellet);
        }

        internal static float ActiveWoundFactor => BulletSpecModel.WoundFactor(ActiveSpec, ActiveSpeed, ActiveTumbling);
    }
}
