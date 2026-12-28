using System;
using System.Collections.Generic;
using System.Reflection;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics.TerminalBallistics;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DummyWarMod.Weapons
{
    /// <summary>
    /// Block 7 Runtime System: Per-instance Ammunition Variant & Centralized Ballistics Manager.
    /// Allows switching ammo type (FMJ / AP / HP / Subsonic / Tracer) per CarriedRifle instance
    /// by safely cloning WeaponDef (never mutating shared WeaponCatalog assets!) and recalculating
    /// velocity, bullet mass, aerodynamic drag, recoil, loudness, and tracer cadence.
    /// </summary>
    public sealed class WeaponAmmoSystem : MonoBehaviour
    {
        public static WeaponAmmoSystem Instance { get; private set; }

        private sealed class RifleAmmoState
        {
            public CarriedRifle Rifle;
            public WeaponDef BaseDef;
            public AmmoVariantKind ActiveVariant;
            public EffectiveAmmoBallistics Effective;
        }

        private readonly Dictionary<int, RifleAmmoState> states = new Dictionary<int, RifleAmmoState>(32);
        private static readonly FieldInfo fiDef = AccessTools.Field(typeof(CarriedRifle), "def");
        private static readonly FieldInfo fiDrops = AccessTools.Field(typeof(WeaponDef), "drops");
        private static readonly FieldInfo[] weaponDefFields = typeof(WeaponDef).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            SceneManager.sceneUnloaded += OnSceneUnloaded;
        }

        private void OnDestroy()
        {
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            states.Clear();
            if (Instance == this) Instance = null;
        }

        private void OnSceneUnloaded(Scene scene)
        {
            states.Clear();
        }

        public AmmoVariantKind GetActiveVariant(CarriedRifle rifle)
        {
            if (rifle == null) return AmmoVariantKind.FMJ;
            if (states.TryGetValue(rifle.GetInstanceID(), out RifleAmmoState st))
                return st.ActiveVariant;
            return AmmoVariantKind.FMJ;
        }

        public EffectiveAmmoBallistics GetEffectiveBallistics(CarriedRifle rifle)
        {
            if (rifle == null || rifle.Def == null)
                return default;

            if (states.TryGetValue(rifle.GetInstanceID(), out RifleAmmoState st))
                return st.Effective;

            var spec = WeaponBallisticsDatabase.ResolveCaliber(rifle.Def.Caliber, rifle.Def.BulletMass, rifle.Def.MuzzleVelocity);
            return WeaponBallisticsDatabase.ApplyAmmoVariant(in spec, AmmoVariantKind.FMJ);
        }

        public AmmoVariantKind CyclePlayerAmmoVariant()
        {
            BattleDirector dir = BattleDirector.Instance;
            if (dir == null || dir.Mode != BattleDirector.ViewMode.Possessed || dir.Possessed == null || !dir.Possessed.Alive)
                return AmmoVariantKind.FMJ;

            CarriedRifle rifle = dir.Possessed.Body != null ? dir.Possessed.Body.Rifle : null;
            if (rifle == null || rifle.Def == null) return AmmoVariantKind.FMJ;

            AmmoVariantKind cur = GetActiveVariant(rifle);
            AmmoVariantKind next = (AmmoVariantKind)(((int)cur + 1) % 5);
            ApplyVariant(rifle, next);

            var eff = GetEffectiveBallistics(rifle);
            dir.Notice?.Invoke($"{rifle.Def.Name}: патрон {eff.VariantTagRu} ({eff.MuzzleVelocityMs:0} м/с, {eff.MuzzleEnergyJoules:0} Дж)");
            return next;
        }

        public void ApplyVariant(CarriedRifle rifle, AmmoVariantKind variant)
        {
            if (rifle == null || rifle.Def == null || fiDef == null) return;

            int id = rifle.GetInstanceID();
            if (!states.TryGetValue(id, out RifleAmmoState st))
            {
                st = new RifleAmmoState
                {
                    Rifle = rifle,
                    BaseDef = CloneDef(rifle.Def),
                    ActiveVariant = AmmoVariantKind.FMJ
                };
                states[id] = st;
            }

            if (st.BaseDef == null) return;
            var calSpec = WeaponBallisticsDatabase.ResolveCaliber(st.BaseDef.Caliber, st.BaseDef.BulletMass, st.BaseDef.MuzzleVelocity);
            var eff = WeaponBallisticsDatabase.ApplyAmmoVariant(in calSpec, variant);
            WeaponDef modDef = CloneDef(st.BaseDef);
            if (modDef == null) return;
            fiDrops?.SetValue(modDef, null); // the copied hold-over table belongs to the previous ammunition
            RoundSpecs.SetVariant(modDef, variant);
            UseRealLoading(ref eff, st.BaseDef, variant);
            modDef.MuzzleVelocity = SanitizePositive(eff.MuzzleVelocityMs, st.BaseDef.MuzzleVelocity);
            modDef.BulletMass = SanitizePositive(eff.BulletMassKg, st.BaseDef.BulletMass);
            modDef.Drag = SanitizeNonNegative(eff.DragCoeff, st.BaseDef.Drag);
            modDef.Recoil = SanitizeNonNegative(st.BaseDef.Recoil * eff.RecoilMultiplier, st.BaseDef.Recoil);
            modDef.Loudness = SanitizeNonNegative(st.BaseDef.Loudness * eff.LoudnessMultiplier, st.BaseDef.Loudness);
            if (variant != AmmoVariantKind.FMJ) modDef.TracerEvery = eff.TracerEvery;

            try
            {
                fiDef.SetValue(rifle, modDef);
                st.ActiveVariant = variant;
                st.Effective = eff;
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("WeaponAmmoSystem.ApplyVariant", ex);
            }
        }

        /// <summary>Invalidates per-instance ammo state when vanilla reuses a rifle object for another weapon.</summary>
        internal void NotifyWeaponSet(CarriedRifle rifle)
        {
            if (rifle != null) states.Remove(rifle.GetInstanceID());
        }

        [HarmonyPatch(typeof(CarriedRifle), nameof(CarriedRifle.SetWeapon))]
        private static class Patch_CarriedRifle_SetWeapon
        {
            private static void Prefix(CarriedRifle __instance)
            {
                Instance?.NotifyWeaponSet(__instance);
            }
        }

        /// <summary>Same barrel, real loading: velocity follows this weapon's own muzzle velocity, not a generic one.</summary>
        private static void UseRealLoading(ref EffectiveAmmoBallistics eff, WeaponDef baseDef, AmmoVariantKind variant)
        {
            BulletSpec ball = BulletSpecModel.Resolve(baseDef.Caliber, baseDef.BulletMass, AmmoVariantKind.FMJ);
            BulletSpec load = BulletSpecModel.Resolve(baseDef.Caliber, baseDef.BulletMass, variant);
            if (ball == null || load == null) return;
            eff.BulletMassKg = load == ball || variant == AmmoVariantKind.HP ? baseDef.BulletMass : load.MassKg;
            eff.MuzzleVelocityMs = baseDef.MuzzleVelocity * (load.RefVelocityMs / ball.RefVelocityMs);
            if (variant == AmmoVariantKind.Subsonic) eff.MuzzleVelocityMs = Mathf.Min(eff.MuzzleVelocityMs, 310f);
            eff.DragCoeff = BulletSpecModel.DragPerMeter(load, eff.MuzzleVelocityMs, false);
            eff.MuzzleEnergyJoules = WeaponBallisticsDatabase.ComputeMuzzleEnergyJoules(eff.BulletMassKg, eff.MuzzleVelocityMs);
            float[] drops = new float[9];
            BulletSpecModel.Tabulate(load, eff.MuzzleVelocityMs, 25f, drops, null);
            eff.DropAt200mMeters = drops[8];
        }

        private static float SanitizePositive(float value, float fallback)
        {
            return (!float.IsNaN(value) && !float.IsInfinity(value) && value > 0f) ? value : fallback;
        }

        private static float SanitizeNonNegative(float value, float fallback)
        {
            return (!float.IsNaN(value) && !float.IsInfinity(value) && value >= 0f) ? value : fallback;
        }

        private static WeaponDef CloneDef(WeaponDef src)
        {
            if (src == null) return null;
            WeaponDef d = new WeaponDef();
            for (int i = 0; i < weaponDefFields.Length; i++)
            {
                FieldInfo f = weaponDefFields[i];
                try { f.SetValue(d, f.GetValue(src)); }
                catch (Exception ex) { ModDiagnostics.LogCaught("WeaponAmmoSystem.CloneDef", ex); }
            }
            return d;
        }
    }
}
