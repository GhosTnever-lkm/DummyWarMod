using System;
using System.Collections.Generic;
using System.Reflection;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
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

            var calSpec = WeaponBallisticsDatabase.ResolveCaliber(st.BaseDef.Caliber, st.BaseDef.BulletMass, st.BaseDef.MuzzleVelocity);
            var eff = WeaponBallisticsDatabase.ApplyAmmoVariant(in calSpec, variant);

            WeaponDef modDef = CloneDef(st.BaseDef);
            modDef.MuzzleVelocity = eff.MuzzleVelocityMs;
            modDef.BulletMass = eff.BulletMassKg;
            modDef.Drag = eff.DragCoeff;
            modDef.Recoil = st.BaseDef.Recoil * eff.RecoilMultiplier;
            modDef.Loudness = st.BaseDef.Loudness * eff.LoudnessMultiplier;
            if (eff.TracerEvery > 0) modDef.TracerEvery = eff.TracerEvery;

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

        private static WeaponDef CloneDef(WeaponDef src)
        {
            if (src == null) return null;
            WeaponDef d = new WeaponDef();
            FieldInfo[] fields = typeof(WeaponDef).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            for (int i = 0; i < fields.Length; i++)
            {
                try { fields[i].SetValue(d, fields[i].GetValue(src)); }
                catch (Exception ex) { ModDiagnostics.LogCaught("WeaponAmmoSystem.CloneDef", ex); }
            }
            return d;
        }
    }
}
