using System;
using System.Collections.Generic;

namespace DummyWarMod.Simulation
{
    /// <summary>
    /// One physical description of a module. The rifle in battle and the bars in the gunsmith both read it,
    /// so the card can never promise something the gun does not do. Multipliers: 1 = unchanged.
    /// </summary>
    public sealed class GunsmithModule
    {
        public int Slot, Index, PriceRub;
        public string NameRu = "", NameEn = "";
        public float Recoil = 1f, Dispersion = 1f, Velocity = 1f, Loudness = 1f, Flash = 1f;
        public float Reload = 1f, Magazine = 1f, Handling = 1f, FireRate = 1f;
        public float MassKg, LengthM;
        public bool Suppressor;
        // Sights change what the shooter sees, not the ballistics of the gun.
        public float SightAccuracy, SightErgo, SightRangeM;
    }

    public static class GunsmithModuleModel
    {
        // Same numbers as UI.GunsmithSlot.
        public const int Optic = 0, Muzzle = 1, Grip = 2, Laser = 3, Flashlight = 4, MagAmmo = 5, Finish = 6, Barrel = 7, Stock = 8, Handguard = 9, Accessory = 10;
        public const int SlotCount = 11;
        public const int RangefinderIndex = 1;

        public static readonly GunsmithModule[] All =
        {
            new GunsmithModule { Slot = Optic, Index = 14, PriceRub = 17500, MassKg = 0.21f, SightAccuracy = 7f, SightErgo = 5f, SightRangeM = 15f },
            new GunsmithModule { Slot = Optic, Index = 15, PriceRub = 39000, MassKg = 0.27f, SightAccuracy = 9f, SightErgo = 8f, SightRangeM = 20f },
            new GunsmithModule { Slot = Optic, Index = 16, PriceRub = 44000, MassKg = 0.36f, SightAccuracy = 12f, SightErgo = 2f, SightRangeM = 70f },
            new GunsmithModule { Slot = Optic, Index = 17, PriceRub = 132000, MassKg = 0.92f, SightAccuracy = 24f, SightRangeM = 240f },

            new GunsmithModule { Slot = Muzzle, Index = 8, PriceRub = 18500, NameRu = "Щелевой компенсатор (-30% отд.)", NameEn = "Slot Compensator (-30% recoil)", Recoil = 0.70f, Dispersion = 0.95f, Loudness = 1.15f, Flash = 1.20f, MassKg = 0.14f, LengthM = 0.088f },
            new GunsmithModule { Slot = Muzzle, Index = 9, PriceRub = 12500, NameRu = "Раструб-ускоритель (+8% темп)", NameEn = "Booster Cone (+8% fire rate)", Recoil = 0.88f, Dispersion = 1.04f, Loudness = 1.28f, Flash = 1.60f, FireRate = 1.08f, MassKg = 0.16f, LengthM = 0.085f },
            new GunsmithModule { Slot = Muzzle, Index = 10, PriceRub = 33000, NameRu = "Танковый тормоз (-42% отд.)", NameEn = "Tank Brake (-42% recoil)", Recoil = 0.58f, Dispersion = 0.98f, Loudness = 1.35f, Flash = 1.50f, MassKg = 0.36f, LengthM = 0.099f },
            new GunsmithModule { Slot = Muzzle, Index = 11, PriceRub = 71000, NameRu = "Гибридный глушитель (+контроль)", NameEn = "Hybrid Suppressor (+control)", Recoil = 0.78f, Dispersion = 0.91f, Loudness = 0.42f, Flash = 0.12f, MassKg = 0.48f, LengthM = 0.151f, Suppressor = true },

            new GunsmithModule { Slot = Grip, Index = 8, PriceRub = 17000, NameRu = "Анатомическая наклонная", NameEn = "Ergonomic Slanted", Recoil = 0.83f, Dispersion = 0.95f, Handling = 0.94f, MassKg = 0.10f },
            new GunsmithModule { Slot = Grip, Index = 9, PriceRub = 26000, NameRu = "Рукоять-сошка (+точн.)", NameEn = "Grip Pod (+accuracy)", Recoil = 0.82f, Dispersion = 0.87f, MassKg = 0.26f },
            new GunsmithModule { Slot = Grip, Index = 10, PriceRub = 11000, NameRu = "Упор для укрытий", NameEn = "Barricade Stop", Recoil = 0.88f, Dispersion = 0.91f, Handling = 0.97f, MassKg = 0.07f },

            new GunsmithModule { Slot = Laser, Index = 5, PriceRub = 24000, NameRu = "Синий ЛЦУ (тонкий)", NameEn = "Blue Laser (slim)" },
            new GunsmithModule { Slot = Laser, Index = 6, PriceRub = 33500, NameRu = "Янтарный комбо-блок (+точн.)", NameEn = "Amber Combo Block (+accuracy)", Dispersion = 0.95f, MassKg = 0.09f },

            new GunsmithModule { Slot = Flashlight, Index = 4, PriceRub = 19500, NameRu = "Дальнобойный луч (115м)", NameEn = "Long-Throw Beam (115m)", MassKg = 0.08f },
            new GunsmithModule { Slot = Flashlight, Index = 5, PriceRub = 14500, NameRu = "Красный ночной (скрытный)", NameEn = "Red Night Light (discreet)" },

            new GunsmithModule { Slot = MagAmmo, Index = 7, PriceRub = 27000, NameRu = "Барабан (+100% патронов)", NameEn = "Drum (+100% rounds)", Magazine = 2f, Reload = 1.35f, Handling = 1.05f, MassKg = 0.85f },
            new GunsmithModule { Slot = MagAmmo, Index = 8, PriceRub = 12500, NameRu = "Спаренные магазины (-38% перезар.)", NameEn = "Coupled Mags (-38% reload)", Reload = 0.62f, MassKg = 0.42f },
            new GunsmithModule { Slot = MagAmmo, Index = 9, PriceRub = 21000, NameRu = "Матчевые патроны (+точн.)", NameEn = "Match Ammo (+accuracy)", Dispersion = 0.82f, Velocity = 0.98f },
            new GunsmithModule { Slot = MagAmmo, Index = 10, PriceRub = 18000, NameRu = "Усиленный заряд (+10% скор.)", NameEn = "Overpressure (+10% velocity)", Velocity = 1.10f, Recoil = 1.12f, Loudness = 1.08f },

            new GunsmithModule { Slot = Barrel, Index = 5, PriceRub = 58000, NameRu = "Карбоновый (+Точн. / легче)", NameEn = "Carbon-Wrapped (+Acc / lighter)", Velocity = 1.05f, Dispersion = 0.86f, Recoil = 1.04f, MassKg = -0.30f, LengthM = 0.072f },
            new GunsmithModule { Slot = Barrel, Index = 6, PriceRub = 47000, NameRu = "Оребрённый тяжёлый (-Отдача)", NameEn = "Finned Heavy (-Recoil)", Velocity = 1.10f, Dispersion = 0.88f, Recoil = 0.84f, MassKg = 0.62f, LengthM = 0.100f },
            new GunsmithModule { Slot = Barrel, Index = 7, PriceRub = 29000, NameRu = "Штурмовой средний (Универсал)", NameEn = "Assault Mid-Length (All-round)", Velocity = 1.03f, Dispersion = 0.95f, Recoil = 0.93f, Handling = 0.96f, MassKg = 0.05f, LengthM = 0.060f },

            new GunsmithModule { Slot = Stock, Index = 6, PriceRub = 12500, NameRu = "Треугольный складной (+Эрго)", NameEn = "Triangle Folder (+Ergo)", Recoil = 0.96f, Handling = 0.94f, MassKg = -0.18f },
            new GunsmithModule { Slot = Stock, Index = 7, PriceRub = 31000, NameRu = "Спортивный ореховый (+Точн.)", NameEn = "Walnut Thumbhole (+Acc)", Recoil = 0.85f, Dispersion = 0.89f, MassKg = 0.10f },
            new GunsmithModule { Slot = Stock, Index = 8, PriceRub = 45000, NameRu = "Карбоновый лёгкий (+Скор. приц.)", NameEn = "Carbon Light (+ADS)", Recoil = 0.94f, Handling = 0.92f, MassKg = -0.38f },
            new GunsmithModule { Slot = Stock, Index = 9, PriceRub = 62000, NameRu = "Шасси высокой точности", NameEn = "Precision Chassis", Recoil = 0.79f, Dispersion = 0.84f, MassKg = 0.55f },

            new GunsmithModule { Slot = Handguard, Index = 6, PriceRub = 26500, NameRu = "Планочное Б-30 (-Отд. / +Стаб.)", NameEn = "B-30 Rail (-Recoil / +Stab)", Recoil = 0.90f, Dispersion = 0.95f, MassKg = 0.18f },
            new GunsmithModule { Slot = Handguard, Index = 7, PriceRub = 41000, NameRu = "Титановые соты (легче)", NameEn = "Titanium Honeycomb (lighter)", Dispersion = 0.97f, Handling = 0.94f, MassKg = -0.28f },
            new GunsmithModule { Slot = Handguard, Index = 8, PriceRub = 9500, NameRu = "Ореховое классическое", NameEn = "Classic Walnut", Recoil = 0.93f, Dispersion = 0.98f, MassKg = 0.12f },
            new GunsmithModule { Slot = Handguard, Index = 9, PriceRub = 22000, NameRu = "С теплоэкраном (+Точн.)", NameEn = "Heat-Shielded (+Acc)", Recoil = 0.95f, Dispersion = 0.91f, MassKg = 0.08f },

            new GunsmithModule { Slot = Accessory, Index = 0, NameRu = "Нет", NameEn = "None" },
            new GunsmithModule { Slot = Accessory, Index = RangefinderIndex, PriceRub = 36000, NameRu = "Лазерный дальномер (дистанция)", NameEn = "Laser Rangefinder (distance)", Dispersion = 0.97f, MassKg = 0.16f },
            new GunsmithModule { Slot = Accessory, Index = 2, PriceRub = 9000, NameRu = "Противовес (-9% отд.)", NameEn = "Counterweight (-9% recoil)", Recoil = 0.91f, Dispersion = 0.97f, MassKg = 0.28f },
            new GunsmithModule { Slot = Accessory, Index = 3, PriceRub = 7500, NameRu = "Боковой патронташ (-14% перезар.)", NameEn = "Side Shell Holder (-14% reload)", Reload = 0.86f, MassKg = 0.17f },
            new GunsmithModule { Slot = Accessory, Index = 4, PriceRub = 28000, NameRu = "Гаситель вибраций (+точн.)", NameEn = "Vibration Damper (+accuracy)", Recoil = 0.95f, Dispersion = 0.90f, MassKg = 0.12f },
            new GunsmithModule { Slot = Accessory, Index = 5, PriceRub = 5500, NameRu = "Быстрый ремень (+скор. приц.)", NameEn = "Quick Sling (+ADS)", Handling = 0.91f, MassKg = 0.06f },
        };

        public static GunsmithModule Find(int slot, int index)
        {
            for (int i = 0; i < All.Length; i++)
                if (All[i].Slot == slot && All[i].Index == index) return All[i];
            return null;
        }

        /// <summary>Adds this catalogue's entries after the original ones, in index order.</summary>
        public static string[] Names(int slot, bool russian, params string[] original)
        {
            var list = new List<string>(original);
            for (GunsmithModule m; (m = Find(slot, list.Count)) != null;) list.Add(russian ? m.NameRu : m.NameEn);
            return list.ToArray();
        }

        public static int[] Prices(int slot, params int[] original)
        {
            var list = new List<int>(original);
            for (GunsmithModule m; (m = Find(slot, list.Count)) != null;) list.Add(m.PriceRub);
            return list.ToArray();
        }

        public static int MagazineCapacity(int slotOption, int stockCapacity)
        {
            if (slotOption == 1) return Math.Max(stockCapacity + 4, (int)Math.Round(stockCapacity * 1.5f));
            GunsmithModule m = Find(MagAmmo, slotOption);
            return m == null ? stockCapacity : Math.Max(1, (int)Math.Round(stockCapacity * m.Magazine));
        }

        /// <summary>Flat-fire estimate without drag: honest enough for a hold-over hint, shown with "≈".</summary>
        public static bool TryDrop(float distanceM, float velocityMs, out float dropM)
        {
            dropM = 0f;
            if (!(distanceM > 0f) || !(velocityMs > 1f) || float.IsInfinity(distanceM) || float.IsInfinity(velocityMs)) return false;
            float t = distanceM / velocityMs;
            dropM = 0.5f * 9.81f * t * t;
            return true;
        }
    }

    public enum GunsmithGoal { Assault = 0, Precision = 1, Stealth = 2, Light = 3 }

    /// <summary>One-click builds. Picks the best compatible part slot by slot using the same stats the player sees.</summary>
    public static class GunsmithAutoBuild
    {
        private static readonly int[] Slots =
        {
            GunsmithModuleModel.Optic, GunsmithModuleModel.Barrel, GunsmithModuleModel.Muzzle, GunsmithModuleModel.Handguard, GunsmithModuleModel.Grip,
            GunsmithModuleModel.Stock, GunsmithModuleModel.MagAmmo, GunsmithModuleModel.Accessory, GunsmithModuleModel.Laser, GunsmithModuleModel.Flashlight
        };

        public static float Score(in OperatorStatSummary s, GunsmithGoal goal)
        {
            float price = s.ReferencePriceRub * 1e-6f; // tie-break only
            switch (goal)
            {
                case GunsmithGoal.Precision: return s.Accuracy + 0.45f * s.WeaponStability + 0.35f * s.VerticalRecoilControl + 0.03f * s.EffectiveRangeM - price;
                case GunsmithGoal.Stealth: return 1.4f * s.Stealth + 0.35f * s.Ergonomics + 0.30f * s.VerticalRecoilControl - price;
                case GunsmithGoal.Light: return s.Ergonomics + s.AdsSpeed - 9f * s.TotalMassKg - price;
                default: return 0.55f * s.VerticalRecoilControl + 0.25f * s.HorizontalRecoilControl + 0.40f * s.Ergonomics + 0.45f * s.AdsSpeed + 0.15f * s.Accuracy - price;
            }
        }

        private static bool Fits(GunsmithGoal goal, int slot, int option)
        {
            if (slot == GunsmithModuleModel.Optic && goal != GunsmithGoal.Precision)
                return option <= 5 || (option >= 13 && option <= 15); // no magnified glass on close-range builds
            if (slot == GunsmithModuleModel.MagAmmo) return option != 2 && option != 3; // tracers are a matter of taste
            return true;
        }

        public static void Build(OperatorProfile p, GunsmithGoal goal, Func<int, int> optionCount, Func<int, int, bool> compatible,
            Action<OperatorProfile, int, int> set, Func<OperatorProfile, OperatorStatSummary> evaluate)
        {
            foreach (int slot in Slots) set(p, slot, 0);
            foreach (int slot in Slots)
            {
                int best = 0;
                float bestScore = Score(evaluate(p), goal);
                for (int i = 1; i < optionCount(slot); i++)
                {
                    if (!Fits(goal, slot, i) || !compatible(slot, i)) continue;
                    set(p, slot, i);
                    float score = Score(evaluate(p), goal);
                    if (score > bestScore) { bestScore = score; best = i; }
                }
                set(p, slot, best);
            }
        }

        public static void Randomize(OperatorProfile p, Random rng, Func<int, int> optionCount, Func<int, int, bool> compatible, Action<OperatorProfile, int, int> set)
        {
            var options = new List<int>();
            foreach (int slot in Slots)
            {
                options.Clear();
                for (int i = 0; i < optionCount(slot); i++) if (compatible(slot, i)) options.Add(i);
                set(p, slot, options.Count > 0 ? options[rng.Next(options.Count)] : 0);
            }
        }
    }
}
