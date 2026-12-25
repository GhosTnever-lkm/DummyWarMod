using System.Collections;
using System.IO;
using CombatSandbox.Demo;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
using DummyWarMod.UI;
using DummyWarMod.Weapons;
using UnityEngine;

namespace DummyWarMod.TestLab
{
    public sealed partial class TestLabRunner
    {
        private static void FullCatalogueKit(WeaponAttachmentConfig cfg, int n)
        {
            cfg.Muzzle = 8 + n % 4 == 10 ? 11 : 8 + n % 4;
            cfg.Grip = 8 + n % 3;
            cfg.Laser = 5 + n % 2;
            cfg.Flashlight = 4 + n % 2;
            cfg.MagAmmo = 7 + n % 4;
            cfg.Barrel = 5 + n % 3;
            cfg.Stock = 6 + n % 4;
            cfg.Handguard = 6 + n % 4;
            cfg.Accessory = (int)AccessoryType.Rangefinder;
        }

        /// <summary>Fits every catalogue module on a real rifle in battle: the numbers must change as declared and come back exactly.</summary>
        private static void AuditModulesOnRifle(CarriedRifle rifle)
        {
            WeaponModSystem mods = WeaponModSystem.Instance;
            string id = rifle.Def.Id;
            Transform mag = rifle.transform.Find("Magazine");
            MeshFilter magMesh = mag != null ? mag.GetComponent<MeshFilter>() : null;
            mods.ApplyAttachments(rifle, new WeaponAttachmentConfig { WeaponId = id }, savePreset: false);
            WeaponDef bare = rifle.Def;
            float recoil = bare.Recoil, spread = bare.Dispersion, speed = bare.MuzzleVelocity, reload = bare.Reload, rpm = bare.Rpm;
            int capacity = bare.Magazine;
            Mesh fullMag = magMesh != null ? magMesh.sharedMesh : null;
            int tested = 0;
            foreach (GunsmithModule m in GunsmithModuleModel.All)
            {
                if (m.Index == 0 || !OperatorLoadoutUI.IsOptionCompatible(bare, (GunsmithSlot)m.Slot, m.Index)) continue;
                var p = new OperatorProfile { PrimaryWeaponId = id };
                for (int s = 0; s <= (int)GunsmithSlot.Accessory; s++) if (s != GunsmithModuleModel.Finish) OperatorLoadoutUI.SetSlotOptionIndex(p, (GunsmithSlot)s, 0);
                OperatorLoadoutUI.SetSlotOptionIndex(p, (GunsmithSlot)m.Slot, m.Index);
                mods.ApplyAttachments(rifle, new WeaponAttachmentConfig
                {
                    WeaponId = id, Optic = p.Optic, Muzzle = p.Muzzle, Grip = p.Grip, Laser = p.Laser, Flashlight = p.Flashlight, MagAmmo = p.MagAmmo,
                    Barrel = p.Barrel, Stock = p.Stock, Handguard = p.Handguard, Accessory = p.Accessory
                }, savePreset: false);
                WeaponDef d = rifle.Def;
                string name = (GunsmithSlot)m.Slot + " " + m.Index;
                if (Mathf.Abs(d.Recoil / recoil - m.Recoil) > 0.02f) TestLabErrorListener.Record($"{name}: recoil x{d.Recoil / recoil:0.00}, declared x{m.Recoil:0.00}", false);
                if (Mathf.Abs(d.Dispersion / spread - m.Dispersion) > 0.02f) TestLabErrorListener.Record($"{name}: spread x{d.Dispersion / spread:0.00}, declared x{m.Dispersion:0.00}", false);
                if (Mathf.Abs(d.MuzzleVelocity / speed - m.Velocity) > 0.02f) TestLabErrorListener.Record($"{name}: velocity x{d.MuzzleVelocity / speed:0.00}, declared x{m.Velocity:0.00}", false);
                if (Mathf.Abs(d.Reload / reload - m.Reload) > 0.02f) TestLabErrorListener.Record($"{name}: reload x{d.Reload / reload:0.00}, declared x{m.Reload:0.00}", false);
                if (Mathf.Abs(d.Rpm / rpm - m.FireRate) > 0.02f) TestLabErrorListener.Record($"{name}: fire rate x{d.Rpm / rpm:0.00}, declared x{m.FireRate:0.00}", false);
                if (d.Magazine != GunsmithModuleModel.MagazineCapacity(p.MagAmmo, capacity)) TestLabErrorListener.Record($"{name}: magazine {d.Magazine}", false);
                tested++;
            }
            mods.ApplyAttachments(rifle, new WeaponAttachmentConfig { WeaponId = id }, savePreset: false);
            WeaponDef after = rifle.Def;
            if (after.Recoil != recoil || after.Dispersion != spread || after.MuzzleVelocity != speed || after.Magazine != capacity || (magMesh != null && magMesh.sharedMesh != fullMag))
                TestLabErrorListener.Record("Removing all modules did not restore the rifle", false);
            Plugin.Log?.LogInfo($"[GUNSMITH_AUDIT] {tested} modules checked on {id} in battle");
        }

        /// <summary>
        /// Visual check of the module catalogue only (about two minutes): every new part on real guns, the drawers,
        /// auto-build, the sight pictures and the mount audit. Files go to TestReports/gunsmith.
        /// </summary>
        private IEnumerator RunGunsmithAudit()
        {
            ActiveScenario = "gunsmith_audit";
            var report = new ScenarioReport { Scenario = "gunsmith_audit", Passed = true };
            string dir = Path.GetFullPath(Path.Combine(TestLabConfig.OutputDir, "..", "gunsmith"));
            Directory.CreateDirectory(dir);
            TestLabErrorListener.Reset();
            Screen.SetResolution(1280, 720, FullScreenMode.Windowed);
            float started = Time.realtimeSinceStartup;
            while ((OperatorLoadoutSystem.Instance == null || LoadingScreen.Busy) && Time.realtimeSinceStartup - started < 20f) yield return null;
            for (int f = 0; f < 20; f++) yield return null;

            OperatorProfile p = OperatorLoadoutSystem.Instance.ActiveProfile;
            OperatorProfile original = p.Clone();

            IEnumerator Shot(string name)
            {
                for (int f = 0; f < 3; f++) yield return null;
                yield return new WaitForEndOfFrame();
                string path = Path.Combine(dir, name + ".png");
                if (PngWriter.CaptureBackbufferToPng(path, out _, out _)) report.Screenshots.Add(path);
                else TestLabErrorListener.Record("Capture failed: " + name, false);
            }

            void Fit(string weapon, int optic, int muzzle, int grip, int laser, int lamp, int mag, int barrel, int stock, int guard, int accessory)
            {
                p.PrimaryWeaponId = weapon; p.WeaponFinishIndex = 0; p.HasUnderbarrelGp25 = false;
                p.MagAmmo = mag; p.Barrel = barrel; p.Stock = stock; p.Handguard = guard; p.Accessory = accessory;
                p.Optic = optic; p.Muzzle = muzzle; p.Grip = grip; p.Laser = laser; p.Flashlight = lamp;
                OperatorLoadoutSystem.FitProfile(p, OperatorLoadoutSystem.FindWeaponDef(weapon));
            }

            void Show(float yaw)
            {
                OperatorLoadoutUI.SetAuditLoadout(p.PrimaryWeaponId, (OpticType)p.Optic, (MuzzleType)p.Muzzle, (GripType)p.Grip, (LaserType)p.Laser, (FlashlightType)p.Flashlight, -1, yaw, 9f, 0f);
            }

            // Each new part appears at least twice, on different families.
            var sets = new (string Id, int[] M)[]
            {
                ("ak74m", new[] { 14, 8, 8, 5, 4, 7, 5, 6, 6, 1 }), ("m4a1", new[] { 15, 9, 9, 6, 5, 8, 7, 7, 7, 2 }),
                ("ak12", new[] { 16, 11, 10, 5, 4, 8, 0, 8, 8, 3 }), ("scarh", new[] { 17, 10, 9, 6, 0, 9, 6, 9, 9, 4 }),
                ("awm", new[] { 17, 10, 3, 0, 0, 9, 6, 9, 0, 1 }), ("akm", new[] { 14, 9, 10, 6, 5, 7, 7, 7, 8, 5 }),
                ("hk416", new[] { 15, 8, 4, 1, 1, 7, 5, 8, 6, 3 }), ("aks74u", new[] { 14, 9, 5, 5, 5, 8, 0, 6, 7, 2 }),
                ("saiga12", new[] { 15, 8, 6, 2, 2, 7, 0, 4, 9, 3 }), ("rpk74", new[] { 16, 11, 9, 3, 4, 10, 6, 5, 6, 4 }),
                ("m110", new[] { 17, 11, 7, 4, 3, 8, 5, 9, 7, 1 }), ("vector", new[] { 15, 0, 8, 5, 5, 8, 0, 8, 0, 5 }),
                ("mp7", new[] { 14, 0, 0, 6, 0, 8, 0, 0, 0, 2 }), ("pkp", new[] { 16, 9, 0, 0, 0, 10, 0, 0, 0, 4 }),
                ("ks23", new[] { 14, 0, 0, 0, 5, 9, 0, 0, 8, 3 }), ("g19", new[] { 5, 8, 0, 5, 5, 9, 0, 0, 0, 0 })
            };
            for (int i = 0; i < sets.Length; i++)
            {
                int[] m = sets[i].M;
                Fit(sets[i].Id, m[0], m[1], m[2], m[3], m[4], m[5], m[6], m[7], m[8], m[9]);
                Show(-26f);
                yield return Shot($"set_{i:00}_{sets[i].Id}_left");
                Show(154f);
                yield return Shot($"set_{i:00}_{sets[i].Id}_right");
            }

            Fit("m4a1", 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
            for (int slot = 0; slot <= (int)GunsmithSlot.Accessory; slot++)
            {
                OperatorLoadoutUI.SetAuditMode(2, exploded: false, ads: false, slotFocus: slot);
                for (int f = 0; f < 6; f++) yield return null;
                yield return Shot("drawer_" + (GunsmithSlot)slot);
            }
            foreach (int optic in new[] { 14, 15, 16, 17 })
            {
                Fit("m4a1", optic, 0, 0, 0, 0, 0, 0, 0, 0, 0);
                OperatorLoadoutUI.SetAuditMode(2, exploded: false, ads: true);
                for (int f = 0; f < 22; f++) yield return null;
                yield return Shot("ads_" + (OpticType)optic);
            }
            WeaponDef def = OperatorLoadoutSystem.FindWeaponDef("ak12");
            foreach (GunsmithGoal goal in System.Enum.GetValues(typeof(GunsmithGoal)))
            {
                p.PrimaryWeaponId = "ak12"; p.HasUnderbarrelGp25 = false;
                GunsmithAutoBuild.Build(p, goal, s => OperatorLoadoutUI.GetSlotOptionCount((GunsmithSlot)s), (s, o) => OperatorLoadoutUI.IsOptionCompatible(def, (GunsmithSlot)s, o),
                    (pr, s, o) => OperatorLoadoutUI.SetSlotOptionIndex(pr, (GunsmithSlot)s, o), pr => OperatorLoadoutUI.EvaluateProfileStats(pr, def));
                Show(-26f);
                yield return Shot("auto_" + goal);
            }

            yield return ReflexBench.Capture(dir);
            RunMass39WeaponAudit(dir);

            foreach (System.Reflection.FieldInfo field in typeof(OperatorProfile).GetFields()) if (!field.IsStatic) field.SetValue(p, field.GetValue(original));
            OperatorLoadoutUI.Close();
            int errors = TestLabErrorListener.ErrorCount, exceptions = TestLabErrorListener.ExceptionCount;
            report.ErrorCount = errors;
            report.ExceptionCount = exceptions;
            TestLabErrorListener.CopyRecentErrors(report.Errors);
            report.Passed = errors == 0 && exceptions == 0 && report.Screenshots.Count >= 40;
            Plugin.Log?.LogInfo($"[GUNSMITH_AUDIT] shots={report.Screenshots.Count} errors={errors} exceptions={exceptions}");
            completedReports.Add(report);
        }
    }
}
