using System;
using System.Collections.Generic;
using System.Reflection;
using CombatSandbox.Demo;
using HarmonyLib;
using UnityEngine;

namespace DummyWarMod.Weapons
{
    /// <summary>
    /// Registers custom weapons into DummyWar's WeaponCatalog, preserving existing IDs,
    /// covering SMGs, integrated-suppressor Spetsnaz 9x39 rifles, battle rifles, heavy .338 / .50 BMG snipers,
    /// SAWs, 4-gauge KS-23M shotgun, and heavy/automatic sidearms — all with native procedural 3D RifleKits!
    /// </summary>
    public static class CustomWeaponRegistry
    {
        private static readonly Color RedTracer = new Color(1f, 0.22f, 0.10f);
        private static readonly Color NatoTracer = new Color(1f, 0.44f, 0.14f);
        private static readonly Color GreenTracer = new Color(0.45f, 1f, 0.30f);

        private static readonly FieldInfo fiCatalogAll = AccessTools.Field(typeof(WeaponCatalog), nameof(WeaponCatalog.All));
        private static readonly FieldInfo fiDefKit = AccessTools.Field(typeof(WeaponDef), "kit");
        private static readonly FieldInfo fiDefLooked = AccessTools.Field(typeof(WeaponDef), "looked");

        private static readonly Dictionary<string, WeaponDef> customById = new Dictionary<string, WeaponDef>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, RifleKit> builtKitsById = new Dictionary<string, RifleKit>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<(string, RifleKit), RifleKit> fittedKits = new Dictionary<(string, RifleKit), RifleKit>();

        internal static void ClearFittedKits()
        {
            foreach (var entry in fittedKits)
                if (entry.Value != null && entry.Value != entry.Key.Item2) UnityEngine.Object.Destroy(entry.Value);
            fittedKits.Clear();
        }
        private static readonly List<WeaponDef> customList = new List<WeaponDef>(16);
        private static bool initialized;

        public static IReadOnlyList<WeaponDef> CustomWeapons => customList;

        public static void RegisterAll()
        {
            if (initialized) return;
            initialized = true;

            try
            {
                BuildDefinitions();

                // Append unique IDs so vanilla weapon indices and saved loadouts remain stable.
                WeaponDef[] existing = WeaponCatalog.All;
                if (existing != null && fiCatalogAll != null)
                {
                    var merged = new List<WeaponDef>(existing.Length + customList.Count);
                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < existing.Length; i++)
                    {
                        if (existing[i] != null && seen.Add(existing[i].Id))
                            merged.Add(existing[i]);
                    }
                    for (int i = 0; i < customList.Count; i++)
                    {
                        if (seen.Add(customList[i].Id))
                            merged.Add(customList[i]);
                    }
                    fiCatalogAll.SetValue(null, merged.ToArray());
                    Plugin.Log?.LogInfo($"[Arsenal] Registered {customList.Count} custom weapons -> total WeaponCatalog.All = {merged.Count}!");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[Arsenal] CustomWeaponRegistry init error: {ex.Message}");
            }
        }

        public static RifleKit EnsureKitBuilt(WeaponDef def)
        {
            if (def == null || string.IsNullOrEmpty(def.Id) || !customById.ContainsKey(def.Id)) return null;
            RifleKit cur = fiDefKit?.GetValue(def) as RifleKit;
            if (cur != null) return cur;

            // Cache per weapon Id so cloned WeaponDefs from WeaponModSystem NEVER rebuild & leak 4 GPU meshes!
            if (!builtKitsById.TryGetValue(def.Id, out RifleKit built) || built == null)
            {
                built = CustomWeaponMeshBuilder.BuildKit(def.Id);
                builtKitsById[def.Id] = built;
            }
            fiDefKit?.SetValue(def, built);
            fiDefLooked?.SetValue(def, true);
            return built;
        }

        private static void BuildDefinitions()
        {
            customList.Clear();
            customById.Clear();
            builtKitsById.Clear();

            Add(new WeaponDef
            {
                Id = "asval",
                Name = "АС «Вал»",
                Caliber = "9×39 мм СП-6",
                Class = WeaponClass.Rifle,
                KitPath = "ModCustom/asval",
                Blurb = "Бесшумный автомат спецназа с интегрированным глушителем и бронебойным дозвуковым патроном СП-6.",
                MuzzleVelocity = 295f,
                BulletMass = 0.0162f,
                Drag = 0.00068f,
                Rpm = 900f,
                Magazine = 20,
                Reload = 2.0f,
                Auto = true,
                Recoil = 0.62f,
                Dispersion = 1.6f,
                Mass = 2.95f,
                Zero = 100f,
                TracerEvery = 0,
                Sound = GunSound.Suppressed,
                Pitch = 0.90f,
                Loudness = 0.28f,
                Suppressed = true,
                Flash = 0.05f,
                CaseKit = "ak74m",
                CaseScale = new Vector3(1.15f, 1.15f, 0.95f),
                Sight = SightKind.Iron,
                EyeRelief = 0.09f,
                Burst = new Vector2Int(3, 5),
                EffectiveRange = 300f
            });

            Add(new WeaponDef
            {
                Id = "vss",
                Name = "ВСС «Винторез»",
                Caliber = "9×39 мм СП-5",
                Class = WeaponClass.Marksman,
                KitPath = "ModCustom/vss",
                Blurb = "Бесшумная снайперская винтовка спецназа с прицелом ПСО-1 4× и тяжёлой бронебойной пулей.",
                MuzzleVelocity = 295f,
                BulletMass = 0.0168f,
                Drag = 0.00064f,
                Rpm = 600f,
                Magazine = 10,
                Reload = 2.1f,
                Auto = true,
                Recoil = 0.68f,
                Dispersion = 0.85f,
                Mass = 3.1f,
                Zero = 100f,
                TracerEvery = 0,
                Sound = GunSound.Suppressed,
                Pitch = 0.88f,
                Loudness = 0.26f,
                Suppressed = true,
                Flash = 0.04f,
                CaseKit = "ak74m",
                CaseScale = new Vector3(1.15f, 1.15f, 0.95f),
                Sight = SightKind.Scope,
                Reticle = Reticle.PSO,
                MinZoom = 4f,
                MaxZoom = 4f,
                EyeRelief = 0.072f,
                Burst = new Vector2Int(1, 2),
                EffectiveRange = 400f
            });

            Add(new WeaponDef
            {
                Id = "akm",
                Name = "АКМ 7.62",
                Caliber = "7.62×39 мм",
                Class = WeaponClass.Rifle,
                KitPath = "ModCustom/akm",
                Blurb = "Классический АКМ 7.62×39: выше пробитие преград и убойность, но ощутимее отдача.",
                MuzzleVelocity = 715f,
                BulletMass = 0.0079f,
                Drag = 0.00125f,
                Rpm = 600f,
                Magazine = 30,
                Reload = 2.3f,
                Auto = true,
                Recoil = 1.28f,
                Dispersion = 2.6f,
                Mass = 3.8f,
                Zero = 100f,
                TracerEvery = 5,
                Tracer = GreenTracer,
                Sound = GunSound.Rifle,
                Pitch = 0.86f,
                Loudness = 1.12f,
                Flash = 1.15f,
                CaseKit = "ak74m",
                CaseScale = new Vector3(1.18f, 1.18f, 1.05f),
                Sight = SightKind.Iron,
                EyeRelief = 0.09f,
                Burst = new Vector2Int(2, 5),
                EffectiveRange = 400f
            });

            Add(new WeaponDef
            {
                Id = "aks74u",
                Name = "АКС-74У «Ксюха»",
                Caliber = "5.45×39 мм",
                Class = WeaponClass.Rifle,
                KitPath = "ModCustom/aks74u",
                Blurb = "Укороченный десантный автомат для тесных помещений CQB: быстрый темп и молниеносное вскидывание.",
                MuzzleVelocity = 735f,
                BulletMass = 0.0034f,
                Drag = 0.00122f,
                Rpm = 735f,
                Magazine = 30,
                Reload = 2.0f,
                Auto = true,
                Recoil = 1.05f,
                Dispersion = 3.2f,
                Mass = 2.7f,
                Zero = 100f,
                TracerEvery = 5,
                Tracer = RedTracer,
                Sound = GunSound.Rifle,
                Pitch = 1.12f,
                Loudness = 1.18f,
                Flash = 1.35f,
                CaseKit = "ak74m",
                Sight = SightKind.Iron,
                EyeRelief = 0.09f,
                Burst = new Vector2Int(3, 7),
                EffectiveRange = 280f
            });

            Add(new WeaponDef
            {
                Id = "scarh",
                Name = "FN SCAR-H",
                Caliber = "7.62×51 мм NATO",
                Class = WeaponClass.Rifle,
                KitPath = "ModCustom/scarh",
                Blurb = "Тяжёлая штурмовая винтовка 7.62×51: пробивает бронежилеты и стены, 20 патронов, автоогонь.",
                MuzzleVelocity = 795f,
                BulletMass = 0.0096f,
                Drag = 0.00084f,
                Rpm = 600f,
                Magazine = 20,
                Reload = 2.4f,
                Auto = true,
                Recoil = 1.38f,
                Dispersion = 1.35f,
                Mass = 4.2f,
                Zero = 100f,
                TracerEvery = 5,
                Tracer = NatoTracer,
                Sound = GunSound.Sniper,
                Pitch = 1.04f,
                Loudness = 1.16f,
                Flash = 1.15f,
                CaseKit = "uar10",
                Sight = SightKind.Iron,
                EyeRelief = 0.095f,
                Burst = new Vector2Int(2, 4),
                EffectiveRange = 650f
            });

            Add(new WeaponDef
            {
                Id = "mp5sd",
                Name = "HK MP5SD",
                Caliber = "9×19 мм",
                Class = WeaponClass.Rifle,
                KitPath = "ModCustom/mp5sd",
                Blurb = "Легендарный бесшумный пистолет-пулемёт спецназа: мягкая отдача, 800 выстр/мин, идеален для CQB.",
                MuzzleVelocity = 285f,
                BulletMass = 0.008f,
                Drag = 0.00145f,
                Rpm = 800f,
                Magazine = 30,
                Reload = 1.95f,
                Auto = true,
                Recoil = 0.42f,
                Dispersion = 3.0f,
                Mass = 2.9f,
                Zero = 50f,
                TracerEvery = 0,
                Sound = GunSound.Suppressed,
                Pitch = 1.18f,
                Loudness = 0.25f,
                Suppressed = true,
                Flash = 0.04f,
                CaseKit = "g17",
                Sight = SightKind.Iron,
                EyeRelief = 0.09f,
                Burst = new Vector2Int(4, 8),
                EffectiveRange = 130f
            });

            Add(new WeaponDef
            {
                Id = "vityaz",
                Name = "ПП-19 «Витязь»",
                Caliber = "9×19 мм",
                Class = WeaponClass.Rifle,
                KitPath = "ModCustom/vityaz",
                Blurb = "Компактный российский ПП на базе АК: высокий контроль в тесных комнатах, 750 выстр/мин.",
                MuzzleVelocity = 380f,
                BulletMass = 0.008f,
                Drag = 0.0014f,
                Rpm = 750f,
                Magazine = 30,
                Reload = 1.9f,
                Auto = true,
                Recoil = 0.50f,
                Dispersion = 3.4f,
                Mass = 2.9f,
                Zero = 50f,
                TracerEvery = 5,
                Tracer = RedTracer,
                Sound = GunSound.Pistol,
                Pitch = 1.05f,
                Loudness = 0.85f,
                Flash = 0.55f,
                CaseKit = "g17",
                Sight = SightKind.Iron,
                EyeRelief = 0.09f,
                Burst = new Vector2Int(4, 8),
                EffectiveRange = 150f
            });

            Add(new WeaponDef
            {
                Id = "vector",
                Name = "KRISS Vector .45",
                Caliber = ".45 ACP",
                Class = WeaponClass.Rifle,
                KitPath = "ModCustom/vector",
                Blurb = "Сверхскорострельный ПП (1200 выстр/мин) с системой гашения вертикального подброса Super-V.",
                MuzzleVelocity = 275f,
                BulletMass = 0.0149f,
                Drag = 0.00095f,
                Rpm = 1200f,
                Magazine = 25,
                Reload = 1.85f,
                Auto = true,
                Recoil = 0.45f,
                Dispersion = 3.8f,
                Mass = 2.7f,
                Zero = 50f,
                TracerEvery = 0,
                Sound = GunSound.Pistol,
                Pitch = 0.92f,
                Loudness = 0.90f,
                Flash = 0.50f,
                CaseKit = "g17",
                CaseScale = new Vector3(1.20f, 1.20f, 1.18f),
                Sight = SightKind.Iron,
                EyeRelief = 0.10f,
                Burst = new Vector2Int(5, 10),
                EffectiveRange = 110f
            });

            Add(new WeaponDef
            {
                Id = "m249",
                Name = "M249 SAW",
                Caliber = "5.56×45 мм",
                Class = WeaponClass.MachineGun,
                KitPath = "ModCustom/m249",
                Blurb = "Ручной пулемёт отделения с коробом на 200 патронов и темпом 800 выстр/мин — подавляет целые улицы.",
                MuzzleVelocity = 915f,
                BulletMass = 0.004f,
                Drag = 0.00105f,
                Rpm = 800f,
                Magazine = 200,
                Reload = 5.8f,
                Auto = true,
                Semi = false,
                BoxMagazine = true,
                Recoil = 0.92f,
                Dispersion = 3.0f,
                Mass = 7.8f,
                Zero = 150f,
                TracerEvery = 4,
                Tracer = NatoTracer,
                Sound = GunSound.Rifle,
                Pitch = 1.02f,
                Loudness = 1.12f,
                Flash = 1.25f,
                CaseKit = "urgi",
                Sight = SightKind.Iron,
                EyeRelief = 0.10f,
                Burst = new Vector2Int(7, 14),
                EffectiveRange = 800f
            });

            Add(new WeaponDef
            {
                Id = "rpk74",
                Name = "РПК-74М",
                Caliber = "5.45×39 мм",
                Class = WeaponClass.MachineGun,
                KitPath = "ModCustom/rpk74",
                Blurb = "Мобильный ручной пулемёт с удлинённым стволом, сошками и магазином на 45 патронов.",
                MuzzleVelocity = 960f,
                BulletMass = 0.0034f,
                Drag = 0.00112f,
                Rpm = 650f,
                Magazine = 45,
                Reload = 2.7f,
                Auto = true,
                Recoil = 0.78f,
                Dispersion = 1.9f,
                Mass = 5.2f,
                Zero = 150f,
                TracerEvery = 4,
                Tracer = RedTracer,
                Sound = GunSound.Rifle,
                Pitch = 0.94f,
                Loudness = 1.08f,
                Flash = 1.10f,
                CaseKit = "ak74m",
                Sight = SightKind.Iron,
                EyeRelief = 0.095f,
                Burst = new Vector2Int(5, 10),
                EffectiveRange = 700f
            });

            Add(new WeaponDef
            {
                Id = "awm",
                Name = "AWM .338 Lapua",
                Caliber = ".338 Lapua Magnum",
                Class = WeaponClass.Marksman,
                KitPath = "ModCustom/awm",
                Blurb = "Высокоточная болтовая снайперская винтовка .338 Lapua: пробивает любую бронеплиту с 1 выстрела.",
                MuzzleVelocity = 936f,
                BulletMass = 0.0162f,
                Drag = 0.00046f,
                Rpm = 38f,
                Magazine = 5,
                Reload = 3.2f,
                Auto = false,
                Recoil = 2.3f,
                Dispersion = 0.35f,
                Mass = 6.9f,
                Zero = 150f,
                TracerEvery = 0,
                Sound = GunSound.Sniper,
                Pitch = 0.84f,
                Loudness = 1.35f,
                Flash = 1.30f,
                CaseKit = "uar10",
                CaseScale = new Vector3(1.25f, 1.25f, 1.32f),
                Sight = SightKind.Scope,
                Reticle = Reticle.Mil,
                MinZoom = 3f,
                MaxZoom = 12f,
                EyeRelief = 0.090f,
                Burst = new Vector2Int(1, 1),
                EffectiveRange = 1400f
            });

            Add(new WeaponDef
            {
                Id = "m82",
                Name = "Barrett M82A1 .50",
                Caliber = "12.7×99 мм (.50 BMG)",
                Class = WeaponClass.Marksman,
                KitPath = "ModCustom/m82",
                Blurb = "Крупнокалиберная антиматериальная винтовка .50 BMG: прошивает стены, броню и оставляет чудовищные повреждения.",
                MuzzleVelocity = 853f,
                BulletMass = 0.045f,
                Drag = 0.00042f,
                Rpm = 70f,
                Magazine = 10,
                Reload = 3.8f,
                Auto = false,
                Recoil = 3.1f,
                Dispersion = 0.70f,
                Mass = 13.5f,
                Zero = 200f,
                TracerEvery = 3,
                Tracer = NatoTracer,
                Sound = GunSound.Sniper,
                Pitch = 0.68f,
                Loudness = 1.65f,
                Flash = 1.80f,
                CaseKit = "uar10",
                CaseScale = new Vector3(1.75f, 1.75f, 1.85f),
                Sight = SightKind.Scope,
                Reticle = Reticle.Mil,
                MinZoom = 4f,
                MaxZoom = 16f,
                EyeRelief = 0.092f,
                Burst = new Vector2Int(1, 1),
                EffectiveRange = 1800f
            });

            Add(new WeaponDef
            {
                Id = "ks23",
                Name = "КС-23М «Дрозд»",
                Caliber = "23×75 мм (4 калибр)",
                Class = WeaponClass.Shotgun,
                KitPath = "ModCustom/ks23",
                Blurb = "Специальный карабин 4-го калибра со стволом от авиапушки: 8 огромных картечин, сокрушительная мощь вблизи.",
                MuzzleVelocity = 385f,
                BulletMass = 0.0072f,
                Drag = 0.0085f,
                Rpm = 95f,
                Magazine = 4,
                Reload = 4.6f,
                Auto = false,
                Recoil = 3.2f,
                Dispersion = 14f,
                Mass = 3.9f,
                Zero = 25f,
                Sound = GunSound.Shotgun,
                Pitch = 0.76f,
                Loudness = 1.40f,
                Flash = 1.65f,
                Pellets = 8,
                PelletSpread = 165f,
                CaseKit = "mp153",
                CaseScale = new Vector3(1.35f, 1.35f, 1.25f),
                Sight = SightKind.Iron,
                EyeRelief = 0.10f,
                Burst = new Vector2Int(1, 1),
                EffectiveRange = 40f
            });

            Add(new WeaponDef
            {
                Id = "deagle",
                Name = "Desert Eagle .50 AE",
                Caliber = ".50 Action Express",
                Class = WeaponClass.Pistol,
                KitPath = "ModCustom/deagle",
                Blurb = "Тяжёлый хромированный пистолет .50 AE: колоссальная энергия пули на ближней дистанции.",
                MuzzleVelocity = 470f,
                BulletMass = 0.0194f,
                Drag = 0.00088f,
                Rpm = 220f,
                Magazine = 7,
                Reload = 1.9f,
                Recoil = 1.45f,
                Dispersion = 5.5f,
                Mass = 2.0f,
                Zero = 35f,
                Sound = GunSound.Sniper,
                Pitch = 1.22f,
                Loudness = 1.25f,
                Flash = 1.25f,
                CaseKit = "g17",
                CaseScale = new Vector3(1.42f, 1.42f, 1.38f),
                Eject = new Vector3(1f, 0.9f, -0.2f),
                EjectSpeed = 2.8f,
                Sight = SightKind.Iron,
                EyeRelief = 0.50f,
                Burst = new Vector2Int(1, 2),
                EffectiveRange = 80f
            });

            Add(new WeaponDef
            {
                Id = "aps",
                Name = "АПС Стечкина",
                Caliber = "9×18 мм ПМ",
                Class = WeaponClass.Pistol,
                KitPath = "ModCustom/aps",
                Blurb = "Автоматический пистолет на 20 патронов с темпом 700 выстр/мин — опасный «последний аргумент» в CQB.",
                MuzzleVelocity = 340f,
                BulletMass = 0.0061f,
                Drag = 0.00148f,
                Rpm = 700f,
                Magazine = 20,
                Reload = 1.75f,
                Auto = true,
                Recoil = 0.62f,
                Dispersion = 7.5f,
                Mass = 1.22f,
                Zero = 25f,
                Sound = GunSound.Pistol,
                Pitch = 1.08f,
                Loudness = 0.92f,
                Flash = 0.50f,
                CaseKit = "g17",
                Eject = new Vector3(1f, 0.9f, -0.2f),
                EjectSpeed = 2.5f,
                Sight = SightKind.Iron,
                EyeRelief = 0.52f,
                Burst = new Vector2Int(3, 6),
                EffectiveRange = 55f
            });

            // --- Wave 3 Arsenal Expansion (31 -> 39 weapons) ---
            Add(new WeaponDef
            {
                Id = "ak12",
                Name = "АК-12 (обр. 2023)",
                Caliber = "5.45×39 мм 7Н22",
                Class = WeaponClass.Rifle,
                KitPath = "ModCustom/ak12",
                Blurb = "Современный модульный автомат с вывешенным цевьём, сплошной планкой Пикатинни и низкой отдачей.",
                MuzzleVelocity = 900f,
                BulletMass = 0.00368f,
                Drag = 0.00084f,
                Rpm = 700f,
                Magazine = 30,
                Reload = 2.05f,
                Auto = true,
                Recoil = 0.82f,
                Dispersion = 1.45f,
                Mass = 3.5f,
                Zero = 100f,
                TracerEvery = 4,
                Tracer = GreenTracer,
                Sound = GunSound.Rifle,
                Pitch = 1.04f,
                Loudness = 1.0f,
                Flash = 0.72f,
                CaseKit = "ak74m",
                Sight = SightKind.Iron,
                EyeRelief = 0.09f,
                Burst = new Vector2Int(2, 5),
                EffectiveRange = 480f
            });

            Add(new WeaponDef
            {
                Id = "hk416",
                Name = "HK416A5",
                Caliber = "5.56×45 мм M855A1",
                Class = WeaponClass.Rifle,
                KitPath = "ModCustom/hk416",
                Blurb = "Штурмовая винтовка спецназа с коротким ходом газового поршня, высокой точностью и быстрой перезарядкой.",
                MuzzleVelocity = 880f,
                BulletMass = 0.00402f,
                Drag = 0.00082f,
                Rpm = 850f,
                Magazine = 30,
                Reload = 1.95f,
                Auto = true,
                Recoil = 0.78f,
                Dispersion = 1.25f,
                Mass = 3.45f,
                Zero = 100f,
                TracerEvery = 4,
                Tracer = NatoTracer,
                Sound = GunSound.Rifle,
                Pitch = 1.10f,
                Loudness = 0.98f,
                Flash = 0.75f,
                CaseKit = "ak74m",
                CaseScale = new Vector3(0.95f, 0.95f, 1.02f),
                Sight = SightKind.Iron,
                EyeRelief = 0.09f,
                Burst = new Vector2Int(2, 5),
                EffectiveRange = 500f
            });

            Add(new WeaponDef
            {
                Id = "m4a1",
                Name = "M4A1 SOPMOD II",
                Caliber = "5.56×45 мм NATO",
                Class = WeaponClass.Rifle,
                KitPath = "ModCustom/m4a1",
                Blurb = "Тактический карабин с цевьём Daniel Defense RIS II, регулируемым прикладом и отличным балансом в CQB.",
                MuzzleVelocity = 865f,
                BulletMass = 0.0040f,
                Drag = 0.00085f,
                Rpm = 800f,
                Magazine = 30,
                Reload = 1.92f,
                Auto = true,
                Recoil = 0.76f,
                Dispersion = 1.35f,
                Mass = 3.25f,
                Zero = 100f,
                TracerEvery = 4,
                Tracer = NatoTracer,
                Sound = GunSound.Rifle,
                Pitch = 1.12f,
                Loudness = 0.96f,
                Flash = 0.78f,
                CaseKit = "ak74m",
                CaseScale = new Vector3(0.95f, 0.95f, 1.02f),
                Sight = SightKind.Iron,
                EyeRelief = 0.09f,
                Burst = new Vector2Int(2, 5),
                EffectiveRange = 460f
            });

            Add(new WeaponDef
            {
                Id = "mp7",
                Name = "HK MP7A2",
                Caliber = "4.6×30 мм AP",
                Class = WeaponClass.Rifle,
                KitPath = "ModCustom/mp7",
                Blurb = "Компактный PDW с бронебойным высокоскоростным патроном 4.6 мм и темпом 950 выстр/мин.",
                MuzzleVelocity = 735f,
                BulletMass = 0.0020f,
                Drag = 0.00105f,
                Rpm = 950f,
                Magazine = 40,
                Reload = 1.78f,
                Auto = true,
                Recoil = 0.44f,
                Dispersion = 2.4f,
                Mass = 1.95f,
                Zero = 75f,
                TracerEvery = 5,
                Tracer = NatoTracer,
                Sound = GunSound.Pistol,
                Pitch = 1.24f,
                Loudness = 0.80f,
                Flash = 0.45f,
                CaseKit = "g17",
                CaseScale = new Vector3(0.75f, 0.75f, 1.15f),
                Sight = SightKind.Iron,
                EyeRelief = 0.10f,
                Burst = new Vector2Int(3, 7),
                EffectiveRange = 200f
            });

            Add(new WeaponDef
            {
                Id = "p90",
                Name = "FN P90",
                Caliber = "5.7×28 мм SS190",
                Class = WeaponClass.Rifle,
                KitPath = "ModCustom/p90",
                Blurb = "Булл-пап PDW с верхним полупрозрачным магазином на 50 бронебойных патронов и почти нулевой отдачей.",
                MuzzleVelocity = 715f,
                BulletMass = 0.00202f,
                Drag = 0.00102f,
                Rpm = 900f,
                Magazine = 50,
                Reload = 2.25f,
                Auto = true,
                Recoil = 0.40f,
                Dispersion = 2.2f,
                Mass = 2.6f,
                Zero = 75f,
                TracerEvery = 6,
                Tracer = NatoTracer,
                Sound = GunSound.Pistol,
                Pitch = 1.28f,
                Loudness = 0.82f,
                Flash = 0.42f,
                CaseKit = "g17",
                CaseScale = new Vector3(0.78f, 0.78f, 1.12f),
                Sight = SightKind.Iron,
                EyeRelief = 0.09f,
                Burst = new Vector2Int(3, 8),
                EffectiveRange = 210f
            });

            Add(new WeaponDef
            {
                Id = "saiga12",
                Name = "Сайга-12К Тактика",
                Caliber = "12/76 Картечь",
                Class = WeaponClass.Shotgun,
                KitPath = "ModCustom/saiga12",
                Blurb = "Полуавтоматический штурмовой дробовик на базе АК с коробчатым магазином на 8 патронов для зачистки зданий.",
                MuzzleVelocity = 405f,
                BulletMass = 0.0038f,
                Drag = 0.0028f,
                Pellets = 8,
                PelletSpread = 120f,
                Rpm = 240f,
                Magazine = 8,
                Reload = 2.35f,
                Auto = false,
                Recoil = 2.15f,
                Dispersion = 4.2f,
                Mass = 3.85f,
                Zero = 35f,
                Sound = GunSound.Shotgun,
                Pitch = 0.94f,
                Loudness = 1.30f,
                Flash = 1.25f,
                CaseKit = "mp153",
                CaseScale = new Vector3(1.0f, 1.0f, 1.0f),
                Sight = SightKind.Iron,
                EyeRelief = 0.10f,
                Burst = new Vector2Int(1, 2),
                EffectiveRange = 55f
            });

            Add(new WeaponDef
            {
                Id = "pkp",
                Name = "ПКП «Печенег»",
                Caliber = "7.62×54 мм R ЛПС",
                Class = WeaponClass.MachineGun,
                KitPath = "ModCustom/pkp",
                Blurb = "Единый пулемёт с принудительным воздушным охлаждением ствола, ленточным питанием на 100 патронов и мощным подавлением.",
                MuzzleVelocity = 825f,
                BulletMass = 0.0096f,
                Drag = 0.00074f,
                Rpm = 650f,
                Magazine = 100,
                Reload = 4.4f,
                Auto = true,
                BoxMagazine = true,
                Recoil = 1.48f,
                Dispersion = 2.1f,
                Mass = 8.7f,
                Zero = 150f,
                TracerEvery = 3,
                Tracer = RedTracer,
                Sound = GunSound.Rifle,
                Pitch = 0.78f,
                Loudness = 1.38f,
                Flash = 1.18f,
                CaseKit = "ak74m",
                CaseScale = new Vector3(1.22f, 1.22f, 1.35f),
                Sight = SightKind.Iron,
                EyeRelief = 0.11f,
                Burst = new Vector2Int(5, 11),
                EffectiveRange = 800f
            });

            Add(new WeaponDef
            {
                Id = "dvl10",
                Name = "DVL-10 «Диверсант»",
                Caliber = ".308 Win AP",
                Class = WeaponClass.Marksman,
                KitPath = "ModCustom/dvl10",
                Blurb = "Бесшумная высокоточная болтовая винтовка Лобаева со встроенным глушителем и оптикой 4–10×.",
                MuzzleVelocity = 790f,
                BulletMass = 0.0113f,
                Drag = 0.00056f,
                Rpm = 42f,
                Magazine = 10,
                Reload = 2.65f,
                Auto = false,
                Recoil = 1.55f,
                Dispersion = 0.35f,
                Mass = 4.3f,
                Zero = 200f,
                TracerEvery = 0,
                Sound = GunSound.Suppressed,
                Pitch = 0.76f,
                Loudness = 0.24f,
                Suppressed = true,
                Flash = 0.03f,
                CaseKit = "ak74m",
                CaseScale = new Vector3(1.18f, 1.18f, 1.24f),
                Sight = SightKind.Scope,
                Reticle = Reticle.Mil,
                MinZoom = 4f,
                MaxZoom = 10f,
                EyeRelief = 0.072f,
                Burst = new Vector2Int(1, 1),
                EffectiveRange = 850f
            });

            Add(new WeaponDef
            {
                Id = "g19",
                Name = "Glock 19 Tactical",
                Caliber = "9×19 мм +P+",
                Class = WeaponClass.Pistol,
                KitPath = "ModCustom/g19",
                Blurb = "Компактный тактический пистолет с облегчённым затвором, резьбой под глушитель и тритиевым прицелом.",
                MuzzleVelocity = 385f,
                BulletMass = 0.0075f,
                Drag = 0.00138f,
                Rpm = 420f,
                Magazine = 15,
                Reload = 1.48f,
                Auto = false,
                Recoil = 0.56f,
                Dispersion = 4.6f,
                Mass = 0.85f,
                Zero = 25f,
                Sound = GunSound.Pistol,
                Pitch = 1.14f,
                Loudness = 0.90f,
                Flash = 0.45f,
                CaseKit = "g17",
                CaseScale = new Vector3(1.0f, 1.0f, 1.0f),
                Eject = new Vector3(1f, 0.9f, -0.2f),
                EjectSpeed = 2.4f,
                Sight = SightKind.Iron,
                EyeRelief = 0.52f,
                Burst = new Vector2Int(1, 3),
                EffectiveRange = 60f
            });

            Add(new WeaponDef
            {
                Id = "x95",
                Name = "IWI X95",
                Caliber = "5.56×45 мм NATO",
                Class = WeaponClass.Rifle,
                KitPath = "ModCustom/x95",
                Blurb = "Компактный булл-пап для штурмовых групп. Быстрые очереди на коротких дистанциях, магазин за рукояткой.",
                MuzzleVelocity = 850f,
                BulletMass = 0.00402f,
                Drag = 0.00082f,
                Rpm = 800f,
                Magazine = 30,
                Reload = 2.05f,
                Auto = true,
                Recoil = 0.83f,
                Dispersion = 1.55f,
                Mass = 3.3f,
                Zero = 100f,
                TracerEvery = 4,
                Tracer = NatoTracer,
                Sound = GunSound.Rifle,
                Pitch = 1.14f,
                Loudness = 1.02f,
                Flash = 0.88f,
                CaseKit = "ak74m",
                CaseScale = new Vector3(0.95f, 0.95f, 1.02f),
                Sight = SightKind.Iron,
                EyeRelief = 0.095f,
                Burst = new Vector2Int(2, 5),
                EffectiveRange = 420f
            });

            Add(new WeaponDef
            {
                Id = "m110",
                Name = "M110 SASS",
                Caliber = "7.62×51 мм NATO",
                Class = WeaponClass.Marksman,
                KitPath = "ModCustom/m110",
                Blurb = "Самозарядная винтовка поддержки. Точные повторные выстрелы без передёргивания затвора, магазин на 20 патронов.",
                MuzzleVelocity = 790f,
                BulletMass = 0.0113f,
                Drag = 0.00075f,
                Rpm = 270f,
                Magazine = 20,
                Reload = 2.35f,
                Auto = false,
                Recoil = 1.28f,
                Dispersion = 0.68f,
                Mass = 5.1f,
                Zero = 200f,
                TracerEvery = 0,
                Sound = GunSound.Sniper,
                Pitch = 0.96f,
                Loudness = 1.14f,
                Flash = 1.05f,
                CaseKit = "uar10",
                Sight = SightKind.Iron,
                EyeRelief = 0.095f,
                Burst = new Vector2Int(1, 1),
                EffectiveRange = 800f
            });
        }

        private static void Add(WeaponDef def)
        {
            customList.Add(def);
            customById[def.Id] = def;
        }

        /// <summary>
        /// Ensures custom RifleKit meshes are lazily built right before CarriedRifle.SetWeapon or WeaponDef.Kit runs!
        /// </summary>
        [HarmonyPatch(typeof(WeaponDef), nameof(WeaponDef.Kit), MethodType.Getter)]
        private static class Patch_WeaponDef_Kit_Getter
        {
            private static bool Prefix(WeaponDef __instance, ref RifleKit __result)
            {
                if (__instance != null && !string.IsNullOrEmpty(__instance.Id) && customById.ContainsKey(__instance.Id))
                {
                    __result = EnsureKitBuilt(__instance);
                    return false;
                }
                return true;
            }

            private static void Postfix(WeaponDef __instance, ref RifleKit __result)
            {
                string id = __instance?.Id;
                if (!initialized || string.IsNullOrEmpty(id) || __result == null || customById.ContainsKey(id) ||
                    string.IsNullOrEmpty(ExternalWeaponMeshLoader.WeaponsDir) ||
                    ExternalWeaponMeshLoader.AssemblyFor(id, __result.Pieces) != null) return;
                var key = (id, __result);
                if (!fittedKits.TryGetValue(key, out var replacement) || replacement == null)
                {
                    replacement = CustomWeaponMeshBuilder.TryFitCatalogKit(id, __result);
                    fittedKits[key] = replacement != null ? replacement : __result;
                }
                if (replacement != null) __result = replacement;
            }
        }
    }
}
