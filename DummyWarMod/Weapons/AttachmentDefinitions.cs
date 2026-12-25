using System;
using System.Collections.Generic;
using CombatSandbox.Demo;
using DummyWarMod.Simulation;
using UnityEngine;

namespace DummyWarMod.Weapons
{
    public enum OpticType
    {
        Stock = 0,
        IronTritium = 1,
        MicroT2_RedDot = 2,
        EOTech_Holo = 3,
        OKP7_Green = 4,
        Trijicon_RMR = 5,
        ACOG_4x = 6,
        Vortex_Razor_1_6x = 7,
        PSO1_4x = 8,
        Leupold_3_12x = 9,
        Nightforce_4_16x = 10,
        FLIR_Thermal_2_8x = 11,
        NVG_1PN93_1_6x = 12,
        HaloCompact = 13,
        Cobra = 14,
        Panorama = 15,
        Prism25 = 16,
        LongRange = 17
    }

    public enum MuzzleType
    {
        Stock = 0,
        Suppressor_SOCOM = 1,
        Suppressor_Heavy = 2,
        Compensator_DTK = 3,
        FlashHider = 4,
        Suppressor_Box = 5,
        Suppressor_Compact = 6,
        Brake_ThreePort = 7,
        Slot_Compensator = 8,
        Booster_Cone = 9,
        Tank_Brake = 10,
        Hybrid_Can = 11
    }

    public enum LaserType
    {
        None = 0,
        Red_PEQ15 = 1,
        Green_Perst4 = 2,
        IR_Tactical = 3,
        Violet_Compact = 4,
        Blue_Slim = 5,
        Amber_Combo = 6
    }

    public enum FlashlightType
    {
        None = 0,
        Tactical_SureFire = 1,
        HighPower_Flood = 2,
        Twin_Lamp = 3,
        Long_Throw = 4,
        Red_Night = 5
    }

    public enum GripType
    {
        None = 0,
        Vertical_Grip = 1,
        Angled_AFG = 2,
        Bipod = 3,
        Stubby = 4,
        HandStop = 5,
        Skeleton_Vertical = 6,
        Compact_Angled = 7,
        Ergo_Slanted = 8,
        Grip_Pod = 9,
        Barricade_Stop = 10
    }

    public enum MagAmmoType
    {
        Stock = 0,
        ExtendedMag = 1,
        Tracers_Red = 2,
        Tracers_Green = 3,
        Subsonic_Stealth = 4,
        ArmorPiercing = 5,
        Speed_Mag = 6,
        Drum = 7,
        Coupled = 8,
        Match = 9,
        Overpressure = 10
    }

    public enum BarrelType
    {
        Stock = 0,
        Short_CQB = 1,
        Heavy_Long = 2,
        Fluted_Match = 3,
        Shrouded = 4,
        Carbon_Wrap = 5,
        Finned_Heavy = 6,
        Assault_Mid = 7
    }

    public enum StockType
    {
        Stock = 0,
        Skeleton_Folded = 1,
        Tactical_Buffer = 2,
        Sniper_CheekRest = 3,
        Wire_PDW = 4,
        Adjustable_DMR = 5,
        Triangle_Folder = 6,
        Sport_Thumbhole = 7,
        Carbon_Light = 8,
        Chassis_Precision = 9
    }

    public enum HandguardType
    {
        Stock = 0,
        Lightweight_MLOK = 1,
        Tactical_QuadRail = 2,
        Carbon_FreeFloat = 3,
        Skeleton_Frame = 4,
        Ribbed_Polymer = 5,
        B30_Rail = 6,
        Honeycomb = 7,
        Walnut_Classic = 8,
        Heat_Shield = 9
    }

    public enum AccessoryType
    {
        None = 0,
        Rangefinder = 1,
        Counterweight = 2,
        Shell_Holder = 3,
        Damper = 4,
        Quick_Sling = 5
    }

    public enum ThermalPalette
    {
        WhiteHot = 0,
        BlackHot = 1,
        IronAmber = 2
    }

    [Serializable]
    public sealed class WeaponAttachmentConfig
    {
        public string WeaponId = "";
        public int Optic;
        public int Muzzle;
        public int Laser;
        public int Flashlight;
        public int Grip;
        public int MagAmmo;
        public int Barrel;
        public int Stock;
        public int Handguard;
        public int Accessory;
        public bool LaserOn = true;
        public bool FlashlightOn = false;
        public int ThermalPalette = 0;

        private const int MaxOpticIndex = (int)OpticType.LongRange;
        private const int MaxMuzzleIndex = (int)MuzzleType.Hybrid_Can;
        private const int MaxLaserIndex = (int)LaserType.Amber_Combo;
        private const int MaxFlashlightIndex = (int)FlashlightType.Red_Night;
        private const int MaxGripIndex = (int)GripType.Barricade_Stop;
        private const int MaxMagAmmoIndex = (int)MagAmmoType.Overpressure;
        private const int MaxBarrelIndex = (int)BarrelType.Assault_Mid;
        private const int MaxStockIndex = (int)StockType.Chassis_Precision;
        private const int MaxHandguardIndex = (int)HandguardType.Heat_Shield;
        private const int MaxAccessoryIndex = (int)AccessoryType.Quick_Sling;
        private const int MaxThermalPaletteIndex = (int)Weapons.ThermalPalette.IronAmber;

        private static int SafeEnumIndex(int raw, int max) => (raw >= 0 && raw <= max) ? raw : 0;

        public OpticType OpticEnum { get => (OpticType)SafeEnumIndex(Optic, MaxOpticIndex); set => Optic = SafeEnumIndex((int)value, MaxOpticIndex); }
        public MuzzleType MuzzleEnum { get => (MuzzleType)SafeEnumIndex(Muzzle, MaxMuzzleIndex); set => Muzzle = SafeEnumIndex((int)value, MaxMuzzleIndex); }
        public LaserType LaserEnum { get => (LaserType)SafeEnumIndex(Laser, MaxLaserIndex); set => Laser = SafeEnumIndex((int)value, MaxLaserIndex); }
        public FlashlightType FlashlightEnum { get => (FlashlightType)SafeEnumIndex(Flashlight, MaxFlashlightIndex); set => Flashlight = SafeEnumIndex((int)value, MaxFlashlightIndex); }
        public GripType GripEnum { get => (GripType)SafeEnumIndex(Grip, MaxGripIndex); set => Grip = SafeEnumIndex((int)value, MaxGripIndex); }
        public MagAmmoType MagAmmoEnum { get => (MagAmmoType)SafeEnumIndex(MagAmmo, MaxMagAmmoIndex); set => MagAmmo = SafeEnumIndex((int)value, MaxMagAmmoIndex); }
        public BarrelType BarrelEnum { get => (BarrelType)SafeEnumIndex(Barrel, MaxBarrelIndex); set => Barrel = SafeEnumIndex((int)value, MaxBarrelIndex); }
        public StockType StockEnum { get => (StockType)SafeEnumIndex(Stock, MaxStockIndex); set => Stock = SafeEnumIndex((int)value, MaxStockIndex); }
        public HandguardType HandguardEnum { get => (HandguardType)SafeEnumIndex(Handguard, MaxHandguardIndex); set => Handguard = SafeEnumIndex((int)value, MaxHandguardIndex); }
        public AccessoryType AccessoryEnum { get => (AccessoryType)SafeEnumIndex(Accessory, MaxAccessoryIndex); set => Accessory = SafeEnumIndex((int)value, MaxAccessoryIndex); }
        public ThermalPalette ThermalPaletteEnum { get => (ThermalPalette)SafeEnumIndex(ThermalPalette, MaxThermalPaletteIndex); set => ThermalPalette = SafeEnumIndex((int)value, MaxThermalPaletteIndex); }

        public void Sanitize()
        {
            if (WeaponId == null) WeaponId = "";
            Optic = SafeEnumIndex(Optic, MaxOpticIndex);
            Muzzle = SafeEnumIndex(Muzzle, MaxMuzzleIndex);
            Laser = SafeEnumIndex(Laser, MaxLaserIndex);
            Flashlight = SafeEnumIndex(Flashlight, MaxFlashlightIndex);
            Grip = SafeEnumIndex(Grip, MaxGripIndex);
            MagAmmo = SafeEnumIndex(MagAmmo, MaxMagAmmoIndex);
            Barrel = SafeEnumIndex(Barrel, MaxBarrelIndex);
            Stock = SafeEnumIndex(Stock, MaxStockIndex);
            Handguard = SafeEnumIndex(Handguard, MaxHandguardIndex);
            Accessory = SafeEnumIndex(Accessory, MaxAccessoryIndex);
            ThermalPalette = SafeEnumIndex(ThermalPalette, MaxThermalPaletteIndex);
        }

        internal void FitTo(WeaponDef weapon)
        {
            Sanitize();
            if (!AttachmentCatalog.IsOpticCompatible(weapon, OpticEnum)) Optic = 0;
            if (!AttachmentCatalog.IsMuzzleCompatible(weapon, MuzzleEnum)) Muzzle = 0;
            if (!AttachmentCatalog.IsBarrelCompatible(weapon, BarrelEnum)) Barrel = 0;
            Underbarrel &= AttachmentCatalog.IsGripCompatible(weapon, GripType.Vertical_Grip);
            if (Underbarrel || !AttachmentCatalog.IsGripCompatible(weapon, GripEnum)) Grip = 0;
            if (!AttachmentCatalog.IsHandguardCompatible(weapon, HandguardEnum)) Handguard = 0;
            if (!AttachmentCatalog.IsStockCompatible(weapon, StockEnum)) Stock = 0;
            if (!AttachmentCatalog.IsMagCompatible(weapon, MagAmmoEnum)) MagAmmo = 0;
            if (!AttachmentCatalog.IsAccessoryCompatible(weapon, AccessoryEnum)) Accessory = 0;
        }

        // Operator equipment, not part of a transferable weapon preset.
        [NonSerialized] public bool Underbarrel;

        public bool IsStock()
        {
            return !Underbarrel && OpticEnum == OpticType.Stock
                && MuzzleEnum == MuzzleType.Stock
                && LaserEnum == LaserType.None
                && FlashlightEnum == FlashlightType.None
                && GripEnum == GripType.None
                && MagAmmoEnum == MagAmmoType.Stock
                && BarrelEnum == BarrelType.Stock
                && StockEnum == StockType.Stock
                && HandguardEnum == HandguardType.Stock
                && AccessoryEnum == AccessoryType.None;
        }

        public WeaponAttachmentConfig Clone()
        {
            var copy = (WeaponAttachmentConfig)MemberwiseClone();
            copy.Sanitize();
            return copy;
        }
    }

    public sealed class OpticSpec
    {
        public OpticType Type;
        public string NameRu;
        public string NameEn;
        public string ModelKey;
        public SightKind SightKind;
        public Reticle Reticle;
        public float MinZoom;
        public float MaxZoom;
        public float EyeRelief;
        public float LensRadius;
        public float SightRiseY;      // Height above rail surface to optic center
        public float Length;
        public bool IsThermal;
        public bool IsNvg;
        public bool IsReflex;
        public Color ReticleColor;
    }

    public static class AttachmentCatalog
    {
        public static readonly OpticSpec[] Optics =
        {
            new OpticSpec { Type = OpticType.Stock, NameRu = "Штатный (Сток)", NameEn = "Stock Sight", SightKind = SightKind.Iron, MinZoom = 1f, MaxZoom = 1f, EyeRelief = 0.09f },
            new OpticSpec { Type = OpticType.IronTritium, NameRu = "Тритиевая мушка", NameEn = "Tritium Glow Irons", ModelKey = "optic_tritium", SightKind = SightKind.Iron, MinZoom = 1f, MaxZoom = 1f, EyeRelief = 0.135f, SightRiseY = 0.0185f, ReticleColor = new Color(0.2f, 1f, 0.35f) },
            new OpticSpec { Type = OpticType.MicroT2_RedDot, NameRu = "Aimpoint Micro T-2 (1×)", NameEn = "Aimpoint Micro T-2 (1x)", ModelKey = "optic_microt2", SightKind = SightKind.Reflex, MinZoom = 1f, MaxZoom = 1f, EyeRelief = 0.19f, LensRadius = 0.013f, SightRiseY = 0.031f, Length = 0.062f, IsReflex = true, ReticleColor = new Color(1f, 0.12f, 0.08f) },
            new OpticSpec { Type = OpticType.EOTech_Holo, NameRu = "EOTech EXPS3 Голограф (1×)", NameEn = "EOTech EXPS3 Holo (1x)", ModelKey = "optic_eotech", SightKind = SightKind.Reflex, MinZoom = 1f, MaxZoom = 1f, EyeRelief = 0.21f, LensRadius = 0.015f, SightRiseY = 0.034f, Length = 0.078f, IsReflex = true, ReticleColor = new Color(1f, 0.15f, 0.08f) },
            new OpticSpec { Type = OpticType.OKP7_Green, NameRu = "ОКП-7 Шеврон (1×)", NameEn = "OKP-7 Green Reflex (1x)", ModelKey = "optic_okp7", SightKind = SightKind.Reflex, MinZoom = 1f, MaxZoom = 1f, EyeRelief = 0.20f, LensRadius = 0.014f, SightRiseY = 0.030f, Length = 0.068f, IsReflex = true, ReticleColor = new Color(0.18f, 1f, 0.3f) },
            new OpticSpec { Type = OpticType.Trijicon_RMR, NameRu = "Trijicon RMR Мини (1×)", NameEn = "Trijicon RMR Mini (1x)", ModelKey = "optic_rmr", SightKind = SightKind.Reflex, MinZoom = 1f, MaxZoom = 1f, EyeRelief = 0.28f, LensRadius = 0.010f, SightRiseY = 0.022f, Length = 0.042f, IsReflex = true, ReticleColor = new Color(1f, 0.06f, 0.04f) },
            new OpticSpec { Type = OpticType.ACOG_4x, NameRu = "Trijicon ACOG TA31 (4×)", NameEn = "Trijicon ACOG 4x", ModelKey = "optic_acog", SightKind = SightKind.Scope, Reticle = Reticle.Mil, MinZoom = 4f, MaxZoom = 4f, EyeRelief = 0.068f, LensRadius = 0.0135f, SightRiseY = 0.034f, Length = 0.135f },
            new OpticSpec { Type = OpticType.Vortex_Razor_1_6x, NameRu = "Vortex Razor LPVO (1–6×)", NameEn = "Vortex Razor LPVO 1-6x", ModelKey = "optic_razor", SightKind = SightKind.Scope, Reticle = Reticle.Mil, MinZoom = 1f, MaxZoom = 6f, EyeRelief = 0.088f, LensRadius = 0.0145f, SightRiseY = 0.036f, Length = 0.215f },
            new OpticSpec { Type = OpticType.PSO1_4x, NameRu = "ПСО-1 Снайперский (4×)", NameEn = "PSO-1 4x Scope", ModelKey = "optic_pso1", SightKind = SightKind.Scope, Reticle = Reticle.PSO, MinZoom = 4f, MaxZoom = 4f, EyeRelief = 0.070f, LensRadius = 0.0135f, SightRiseY = 0.036f, Length = 0.215f },
            new OpticSpec { Type = OpticType.Leupold_3_12x, NameRu = "Leupold Mk4 Mil-Dot (3–12×)", NameEn = "Leupold Mk4 3-12x", ModelKey = "optic_leupold", SightKind = SightKind.Scope, Reticle = Reticle.Mil, MinZoom = 3f, MaxZoom = 12f, EyeRelief = 0.090f, LensRadius = 0.0155f, SightRiseY = 0.037f, Length = 0.265f },
            new OpticSpec { Type = OpticType.Nightforce_4_16x, NameRu = "Nightforce ATACR (4–16×)", NameEn = "Nightforce ATACR 4-16x", ModelKey = "optic_nightforce", SightKind = SightKind.Scope, Reticle = Reticle.Mil, MinZoom = 4f, MaxZoom = 16f, EyeRelief = 0.092f, LensRadius = 0.0165f, SightRiseY = 0.038f, Length = 0.295f },
            new OpticSpec { Type = OpticType.FLIR_Thermal_2_8x, NameRu = "FLIR ТЕПЛОВИЗОР (2–8×)", NameEn = "FLIR Thermal Scope 2-8x", ModelKey = "optic_thermal", SightKind = SightKind.Scope, Reticle = Reticle.Mil, MinZoom = 2f, MaxZoom = 8f, EyeRelief = 0.082f, LensRadius = 0.0155f, SightRiseY = 0.037f, Length = 0.195f, IsThermal = true },
            new OpticSpec { Type = OpticType.NVG_1PN93_1_6x, NameRu = "1ПН93 НОЧНОЙ ПНВ (2–6×)", NameEn = "1PN93 NVG Scope 2-6x", ModelKey = "optic_nvg", SightKind = SightKind.Scope, Reticle = Reticle.Mil, MinZoom = 2f, MaxZoom = 6f, EyeRelief = 0.080f, LensRadius = 0.0150f, SightRiseY = 0.036f, Length = 0.190f, IsNvg = true },
            new OpticSpec { Type = OpticType.HaloCompact, NameRu = "Кольцо К-1 (1×)", NameEn = "Halo K-1 (1x)", ModelKey = "optic_halo", SightKind = SightKind.Reflex, MinZoom = 1f, MaxZoom = 1f, EyeRelief = 0.18f, LensRadius = 0.012f, SightRiseY = 0.028f, Length = 0.049f, IsReflex = true, ReticleColor = new Color(0.26f, 1f, 0.40f) },
            new OpticSpec { Type = OpticType.Cobra, NameRu = "Кобра открытый (1×)", NameEn = "Cobra Open Reflex (1x)", ModelKey = "optic_cobra", SightKind = SightKind.Reflex, MinZoom = 1f, MaxZoom = 1f, EyeRelief = 0.21f, LensRadius = 0.013f, SightRiseY = 0.031f, Length = 0.075f, IsReflex = true, ReticleColor = new Color(1f, 0.16f, 0.08f) },
            new OpticSpec { Type = OpticType.Panorama, NameRu = "Панорама широкий (1×)", NameEn = "Panorama Wide Reflex (1x)", ModelKey = "optic_panorama", SightKind = SightKind.Reflex, MinZoom = 1f, MaxZoom = 1f, EyeRelief = 0.22f, LensRadius = 0.016f, SightRiseY = 0.0365f, Length = 0.066f, IsReflex = true, ReticleColor = new Color(1f, 0.62f, 0.10f) },
            new OpticSpec { Type = OpticType.Prism25, NameRu = "Призма П-25 (2.5×)", NameEn = "P-25 Prism (2.5x)", ModelKey = "optic_prism25", SightKind = SightKind.Scope, Reticle = Reticle.Mil, MinZoom = 2.5f, MaxZoom = 2.5f, EyeRelief = 0.074f, LensRadius = 0.0144f, SightRiseY = 0.034f, Length = 0.119f },
            new OpticSpec { Type = OpticType.LongRange, NameRu = "Дальний «Рубеж» (5–25×)", NameEn = "Rubezh Long Range (5-25x)", ModelKey = "optic_longrange", SightKind = SightKind.Scope, Reticle = Reticle.Mil, MinZoom = 5f, MaxZoom = 25f, EyeRelief = 0.094f, LensRadius = 0.0182f, SightRiseY = 0.046f, Length = 0.343f }
        };

        public static OpticSpec GetOptic(OpticType t)
        {
            int idx = (int)t;
            if (idx >= 0 && idx < Optics.Length && Optics[idx].Type == t) return Optics[idx];
            for (int i = 0; i < Optics.Length; i++)
            {
                if (Optics[i].Type == t) return Optics[i];
            }
            return Optics[0];
        }

        public static readonly string[] MuzzleNamesRu = GunsmithModuleModel.Names(GunsmithModuleModel.Muzzle, true, "Штатный", "Глушитель SOCOM / ПБС", "Тяжёлый глушитель (Стелс)", "ДТК Компенсатор (-28% отд.)", "Пламегаситель", "Прямоугольный глушитель", "Компактный глушитель", "Трёхкамерный тормоз (-34% отд.)");
        public static readonly string[] MuzzleNamesEn = GunsmithModuleModel.Names(GunsmithModuleModel.Muzzle, false, "Stock", "SOCOM / PBS Suppressor", "Heavy Stealth Suppressor", "DTK Compensator (-28% recoil)", "Flash Hider", "Box Suppressor", "Compact Suppressor", "Three-Port Brake (-34% recoil)");

        public static readonly string[] LaserNamesRu = GunsmithModuleModel.Names(GunsmithModuleModel.Laser, true, "Нет", "PEQ-15 Красный ЛЦУ", "Перст-4 Зелёный ЛЦУ", "ИК-Лазер (для Тепло/ПНВ)", "Фиолетовый ЛЦУ (компакт)");
        public static readonly string[] LaserNamesEn = GunsmithModuleModel.Names(GunsmithModuleModel.Laser, false, "None", "PEQ-15 Red Laser", "Perst-4 Green Laser", "IR Laser (Thermal/NVG)", "Violet Laser (compact)");

        public static readonly string[] FlashlightNamesRu = GunsmithModuleModel.Names(GunsmithModuleModel.Flashlight, true, "Нет", "SureFire Тактический фонарь", "Мощный прожектор (70м)", "Двойной фонарь");
        public static readonly string[] FlashlightNamesEn = GunsmithModuleModel.Names(GunsmithModuleModel.Flashlight, false, "None", "SureFire Tactical Light", "High-Power Floodlight (70m)", "Twin Lamp");

        public static readonly string[] GripNamesRu = GunsmithModuleModel.Names(GunsmithModuleModel.Grip, true, "Нет", "Вертикальная (-20% отд.)", "Угловая AFG (+скор. приц.)", "Тактические сошки (-40% лёжа)", "Короткая рукоятка", "Упор для ладони", "Скелетная вертикальная", "Компактная угловая");
        public static readonly string[] GripNamesEn = GunsmithModuleModel.Names(GunsmithModuleModel.Grip, false, "None", "Vertical Grip (-20% recoil)", "Angled AFG (+ADS speed)", "Tactical Bipod (-40% prone)", "Stubby grip", "Hand stop", "Skeleton vertical", "Compact angled");

        public static readonly string[] MagAmmoNamesRu = GunsmithModuleModel.Names(GunsmithModuleModel.MagAmmo, true, "Штатный", "Увеличенный магазин (+50%)", "Красные трассеры (все)", "Зелёные трассеры (все)", "Дозвуковые (Тихие)", "Бронебойные (+скорость)", "Быстрый магазин (-25% перезар.)");
        public static readonly string[] MagAmmoNamesEn = GunsmithModuleModel.Names(GunsmithModuleModel.MagAmmo, false, "Stock", "Extended Mag (+50%)", "Full Red Tracers", "Full Green Tracers", "Subsonic Stealth", "Armor Piercing (+velocity)", "Speed Mag (-25% reload)");

        public static readonly string[] BarrelNamesRu = GunsmithModuleModel.Names(GunsmithModuleModel.Barrel, true,
            "Штатный ствол",
            "Укороченный CQB (+Эрго / +ADS)",
            "Удлинённый тяжёлый (+Скор. / +Точн.)",
            "Каннелированный матчовый (Баланс)",
            "В перфорированном кожухе (-Отдача)");
        public static readonly string[] BarrelNamesEn = GunsmithModuleModel.Names(GunsmithModuleModel.Barrel, false,
            "Stock Barrel",
            "Short CQB Barrel (+Ergo / +ADS)",
            "Heavy Extended Barrel (+Vel / +Acc)",
            "Fluted Match Barrel (Balanced)",
            "Shrouded Barrel (-Recoil)");

        public static readonly string[] StockNamesRu = GunsmithModuleModel.Names(GunsmithModuleModel.Stock, true,
            "Штатный приклад",
            "Складной скелетный (+Эрго / CQB)",
            "Тактический буфер (-Отдача / +Стаб.)",
            "Снайперский с щекой (+Точн. / +Стаб.)",
            "Проволочный PDW (+Эрго / +ADS)",
            "Регулируемый DMR (-Отдача / +Точн.)");
        public static readonly string[] StockNamesEn = GunsmithModuleModel.Names(GunsmithModuleModel.Stock, false,
            "Stock Buttstock",
            "Skeleton Folding (+Ergo / CQB)",
            "Tactical Buffer (-Recoil / +Stab)",
            "Marksman Cheek-Rest (+Acc / +Stab)",
            "Wire PDW (+Ergo / +ADS)",
            "Adjustable DMR (-Recoil / +Acc)");

        public static readonly string[] HandguardNamesRu = GunsmithModuleModel.Names(GunsmithModuleModel.Handguard, true,
            "Штатное цевьё",
            "Облегчённое M-LOK (+Эрго / +ADS)",
            "Тактический Quad-Rail (-Отд. / +Стаб.)",
            "Карбон Free-Float (+Точн. / +Эрго)",
            "Скелетное (+Эрго / легче)",
            "Ребристый полимер (-Отд.)");
        public static readonly string[] HandguardNamesEn = GunsmithModuleModel.Names(GunsmithModuleModel.Handguard, false,
            "Stock Handguard",
            "Lightweight M-LOK (+Ergo / +ADS)",
            "Tactical Quad-Rail (-Recoil / +Stab)",
            "Carbon Free-Float (+Acc / +Ergo)",
            "Skeleton (+Ergo / lighter)",
            "Ribbed Polymer (-Recoil)");

        public static readonly string[] AccessoryNamesRu = GunsmithModuleModel.Names(GunsmithModuleModel.Accessory, true);
        public static readonly string[] AccessoryNamesEn = GunsmithModuleModel.Names(GunsmithModuleModel.Accessory, false);

        private static bool HasIdToken(WeaponDef w, string token)
        {
            return w != null && !string.IsNullOrEmpty(w.Id)
                && w.Id.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsLauncher(WeaponDef w)
        {
            return HasIdToken(w, "rpg") || HasIdToken(w, "rgm");
        }

        private static bool IsCompactSmgOrPdw(WeaponDef w)
        {
            return HasIdToken(w, "p90") || HasIdToken(w, "mp7")
                || HasIdToken(w, "vector") || HasIdToken(w, "vityaz")
                || HasIdToken(w, "mp5sd");
        }

        private static bool IsMonolithBullpup(WeaponDef w)
        {
            return HasIdToken(w, "p90");
        }

        /// <summary>
        /// Real weapon-class compatibility checks (prevents nonsensical combos like sniper scopes on pistols/SMGs,
        /// double suppressors on integrally suppressed platforms, or incompatible furniture on bullpups/launchers).
        /// </summary>
        public static bool IsOpticCompatible(WeaponDef w, OpticType optic)
        {
            if (w == null || optic == OpticType.Stock) return true;
            if (w.Pistol)
            {
                // Keep slide-mounted pistol optics compact; rifle-sized Micro T2 overhangs pistol slides.
                return optic == OpticType.IronTritium
                    || optic == OpticType.Trijicon_RMR;
            }
            if (IsCompactSmgOrPdw(w) || IsLauncher(w))
            {
                return optic == OpticType.IronTritium
                    || optic == OpticType.Trijicon_RMR
                    || optic == OpticType.MicroT2_RedDot
                    || optic == OpticType.EOTech_Holo
                    || optic == OpticType.OKP7_Green
                    || optic == OpticType.HaloCompact
                    || optic == OpticType.Cobra
                    || optic == OpticType.Panorama;
            }
            if (w.Class == WeaponClass.Shotgun)
            {
                return optic != OpticType.Leupold_3_12x && optic != OpticType.Nightforce_4_16x && optic != OpticType.LongRange;
            }
            return true;
        }

        /// <summary>
        /// True for platforms with an integral built-in suppressor (AS VAL, VSS, MP5SD, DVL-10).
        /// </summary>
        public static bool IsIntegralSuppressed(WeaponDef w)
        {
            if (w == null || !w.Suppressed || string.IsNullOrEmpty(w.Id)) return false;
            return w.Id.IndexOf("val", StringComparison.OrdinalIgnoreCase) >= 0
                || w.Id.IndexOf("vss", StringComparison.OrdinalIgnoreCase) >= 0
                || w.Id.IndexOf("mp5sd", StringComparison.OrdinalIgnoreCase) >= 0
                || w.Id.IndexOf("dvl", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static bool IsMuzzleCompatible(WeaponDef w, MuzzleType muzzle)
        {
            if (w == null || muzzle == MuzzleType.Stock) return true;
            // Integral-suppressor platforms keep their built-in suppressor with no double-stacked external cans/muzzles.
            if (IsIntegralSuppressed(w)) return false;
            // Launchers cannot mount rifle suppressors or muzzle brakes.
            if (IsLauncher(w)) return false;
            // 23mm KS-23 barrel is wider than standard 21-23mm rifle brakes/flash hiders/SOCOM cans.
            if (HasIdToken(w, "ks23") && muzzle != MuzzleType.Suppressor_Heavy) return false;
            if (muzzle == MuzzleType.Tank_Brake && w.Class != WeaponClass.Marksman && w.Class != WeaponClass.MachineGun) return false;
            if (w.Pistol && (muzzle == MuzzleType.Hybrid_Can || muzzle == MuzzleType.Booster_Cone)) return false;
            if (w.Pistol && muzzle == MuzzleType.Suppressor_Heavy) return false;
            return true;
        }

        public static bool IsGripCompatible(WeaponDef w, GripType grip)
        {
            if (w == null || grip == GripType.None) return true;
            if (w.Pistol || IsLauncher(w) || IsMonolithBullpup(w)) return false;
            return true;
        }

        public static bool IsAccessoryCompatible(WeaponDef w, AccessoryType accessory)
        {
            return w == null || accessory == AccessoryType.None || (!w.Pistol && !IsLauncher(w));
        }

        /// <summary>Drums and coupled boxes need a detachable box magazine; ammunition fits everything except launchers.</summary>
        public static bool IsMagCompatible(WeaponDef w, MagAmmoType mag)
        {
            if (w == null || mag <= MagAmmoType.Speed_Mag) return true;
            if (IsLauncher(w)) return false;
            if (mag != MagAmmoType.Drum && mag != MagAmmoType.Coupled) return true;
            if (w.Pistol || HasIdToken(w, "p90") || HasIdToken(w, "pkm") || HasIdToken(w, "pkp") || HasIdToken(w, "m249") || HasIdToken(w, "m60")
                || HasIdToken(w, "ks23") || HasIdToken(w, "mp153") || HasIdToken(w, "m4super")) return false;
            return mag == MagAmmoType.Coupled || w.Class != WeaponClass.Marksman;
        }

        public static bool IsBarrelCompatible(WeaponDef w, BarrelType barrel)
        {
            if (w == null || barrel == BarrelType.Stock) return true;
            if (IsLauncher(w) || IsIntegralSuppressed(w)) return false;
            if (w.Pistol) return barrel == BarrelType.Fluted_Match;
            return true;
        }

        public static bool IsStockCompatible(WeaponDef w, StockType stock)
        {
            if (w == null || stock == StockType.Stock) return true;
            if (HasIdToken(w, "x95")) return false; // Integral buttplate, independent lower rail.
            // One piece of wood is both grip and butt: a second stock would stick out beside it.
            if (HasIdToken(w, "vss") || HasIdToken(w, "svd") || HasIdToken(w, "ks23")) return false;
            if (w.Pistol || IsLauncher(w) || IsMonolithBullpup(w)) return false;
            return true;
        }

        public static bool IsHandguardCompatible(WeaponDef w, HandguardType hg)
        {
            if (w == null || hg == HandguardType.Stock) return true;
            if (w.Pistol || IsLauncher(w) || IsMonolithBullpup(w)) return false;
            if (hg == HandguardType.Honeycomb && HasIdToken(w, "aks74u")) return false; // its wide stock fore-end shows through the open cells
            return true;
        }
    }
}
