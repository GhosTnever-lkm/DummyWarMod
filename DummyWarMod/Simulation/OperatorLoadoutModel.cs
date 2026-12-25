using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DummyWarMod.Simulation
{
    /// <summary>
    /// Pure simulation & persistence model for the player's customizable Operator / Character Loadout.
    /// Zero Unity dependencies so it can be thoroughly unit-tested in DummyWarMod.Tests.
    /// </summary>
    public sealed class OperatorProfile
    {
        public string PresetName = "Штурм Альфа";
        public string Callsign = "ПРИЗРАК-01";
        public int Team = 0;                 // 0 = Alpha, 1 = Bravo
        public int RoleIndex = 0;            // 0..6
        public int CamoIndex = 0;            // 0..5
        public int ArmorTier = 1;            // 0..3
        public string PrimaryWeaponId = "ak12";
        public string SidearmWeaponId = "g19";
        public int WeaponFinishIndex = 0;    // 0..5

        // Gunsmith attachments (matches DummyWarMod.Weapons enum indices)
        public int Optic = 3;                // EOTech_Holo
        public int Muzzle = 1;               // Suppressor_SOCOM
        public int Laser = 1;                // Red_PEQ15
        public int Flashlight = 0;           // None
        public int Grip = 1;                 // Vertical_Grip
        public int MagAmmo = 1;              // ExtendedMag
        public int Barrel = 0;               // Stock
        public int Stock = 0;                // Stock
        public int Handguard = 0;            // Stock
        public int Accessory = 0;            // None
        public bool LaserOn = true;
        public bool FlashlightOn = false;
        public int ThermalPalette = 0;       // WhiteHot

        // Tactical gear & 12-slot OPERATOR customization (backward-compatible INI defaults)
        public int GrenadeCount = 3;         // 0..6
        public bool HasNvg = true;
        public bool HasUnderbarrelGp25 = false;
        public bool HasRiotShield = false;
        public bool HasFpvDrone = false;
        public bool HasAtgm = false;
        public bool AutoSpawnOnBattleStart = false;

        // 01..12 OPERATOR visual & functional gear slots
        public int HelmetStyle = 0;          // 0=FAST XP, 1=OPS-CORE + Visor, 2=6B47/Altyn, 3=Cap/Boonie, 4=None
        public int HelmetColor = 0;          // 0..7
        public int EyewearStyle = 0;         // 0=Ballistic, 1=Gatorz, 2=Enclosed Goggles, 3=None
        public int EarproStyle = 0;          // 0=Peltor ComTac, 1=Helmet Headset, 2=None
        public int FaceStyle = 0;            // 0=Balaclava, 1=Half-Mask, 2=Respirator, 3=Open Face
        public int TopStyle = 0;             // 0=Combat Shirt G3, 1=Gorka/Parka, 2=Spetsnaz Jacket
        public int PatchStyle = 0;           // 0=IFF Squad, 1=Callsign Skull, 2=Med Cross, 3=None
        public int VestStyle = 1;            // 0=Chest Rig, 1=JPC 2.0, 2=6B45/FCPC, 3=Heavy Assault (synced with ArmorTier)
        public int VestColor = 0;            // 0..7
        public int VestPouchPreset = 0;      // Level-3: 0=3x AR/AK, 1=6x Assault, 2=DMR/Sniper, 3=MG Box
        public bool HasChestPhone = true;    // Level-3: ATAK chest phone
        public bool HasChestRadio = true;    // Level-3: PRC-152 radio + antenna
        public bool HasIfakPouch = true;     // Level-3: IFAK medical pouch
        public int BackpackStyle = 1;        // 0=None, 1=Assault Pack, 2=Med Pack, 3=Sapper/EW Pack
        public int BeltStyle = 0;            // 0=Warbelt + Holster, 1=Bison Belt, 2=None
        public int GlovesStyle = 0;          // 0=Mechanix, 1=Armored Knuckle, 2=None
        public int GlovesColor = 2;          // 0..7
        public int PantsStyle = 0;           // 0=Knee Pads, 1=Field
        public int PantsColor = 0;           // 0..7
        public int BootsStyle = 0;           // 0=Lowa Tactical, 1=Heavy Assault

        public void Sanitize()
        {
            if (string.IsNullOrWhiteSpace(PresetName)) PresetName = "Слот";
            PresetName = PresetName.Trim();
            if (PresetName.Length > 28) PresetName = PresetName.Substring(0, 28);

            if (string.IsNullOrWhiteSpace(Callsign)) Callsign = "ПРИЗРАК-01";
            Callsign = Callsign.Trim();
            if (Callsign.Length > 24) Callsign = Callsign.Substring(0, 24);

            Team = Team == 1 ? 1 : 0;
            RoleIndex = ClampInt(RoleIndex, 0, OperatorLoadoutModel.RoleNamesRu.Length - 1);
            CamoIndex = ClampInt(CamoIndex, 0, OperatorLoadoutModel.CamoNamesRu.Length - 1);
            ArmorTier = ClampInt(ArmorTier, 0, OperatorLoadoutModel.ArmorNamesRu.Length - 1);
            WeaponFinishIndex = ClampInt(WeaponFinishIndex, 0, OperatorLoadoutModel.WeaponFinishNamesRu.Length - 1);

            if (string.IsNullOrWhiteSpace(PrimaryWeaponId)) PrimaryWeaponId = "ak12";
            if (string.IsNullOrWhiteSpace(SidearmWeaponId)) SidearmWeaponId = "g19";

            Optic = ClampInt(Optic, 0, OperatorLoadoutModel.OpticPricesRub.Length - 1);
            Muzzle = ClampInt(Muzzle, 0, OperatorLoadoutModel.MuzzlePricesRub.Length - 1);
            Laser = ClampInt(Laser, 0, OperatorLoadoutModel.LaserPricesRub.Length - 1);
            Flashlight = ClampInt(Flashlight, 0, OperatorLoadoutModel.FlashlightPricesRub.Length - 1);
            Grip = ClampInt(Grip, 0, OperatorLoadoutModel.GripPricesRub.Length - 1);
            MagAmmo = ClampInt(MagAmmo, 0, OperatorLoadoutModel.MagAmmoPricesRub.Length - 1);
            Barrel = ClampInt(Barrel, 0, OperatorLoadoutModel.BarrelPricesRub.Length - 1);
            Stock = ClampInt(Stock, 0, OperatorLoadoutModel.StockPricesRub.Length - 1);
            Handguard = ClampInt(Handguard, 0, OperatorLoadoutModel.HandguardPricesRub.Length - 1);
            Accessory = ClampInt(Accessory, 0, OperatorLoadoutModel.AccessoryPricesRub.Length - 1);
            ThermalPalette = ClampInt(ThermalPalette, 0, 2);
            GrenadeCount = ClampInt(GrenadeCount, 0, 6);

            HelmetStyle = ClampInt(HelmetStyle, 0, OperatorLoadoutModel.HelmetStyleNamesRu.Length - 1);
            HelmetColor = ClampInt(HelmetColor, 0, OperatorLoadoutModel.CamoNamesRu.Length - 1);
            EyewearStyle = ClampInt(EyewearStyle, 0, OperatorLoadoutModel.EyewearStyleNamesRu.Length - 1);
            EarproStyle = ClampInt(EarproStyle, 0, OperatorLoadoutModel.EarproStyleNamesRu.Length - 1);
            FaceStyle = ClampInt(FaceStyle, 0, OperatorLoadoutModel.FaceStyleNamesRu.Length - 1);
            TopStyle = ClampInt(TopStyle, 0, OperatorLoadoutModel.TopStyleNamesRu.Length - 1);
            PatchStyle = ClampInt(PatchStyle, 0, OperatorLoadoutModel.PatchStyleNamesRu.Length - 1);
            VestStyle = ClampInt(VestStyle, 0, OperatorLoadoutModel.VestStyleNamesRu.Length - 1);
            VestColor = ClampInt(VestColor, 0, OperatorLoadoutModel.CamoNamesRu.Length - 1);
            VestPouchPreset = ClampInt(VestPouchPreset, 0, OperatorLoadoutModel.VestPouchPresetNamesRu.Length - 1);
            BackpackStyle = ClampInt(BackpackStyle, 0, OperatorLoadoutModel.BackpackStyleNamesRu.Length - 1);
            BeltStyle = ClampInt(BeltStyle, 0, OperatorLoadoutModel.BeltStyleNamesRu.Length - 1);
            GlovesStyle = ClampInt(GlovesStyle, 0, OperatorLoadoutModel.GlovesStyleNamesRu.Length - 1);
            GlovesColor = ClampInt(GlovesColor, 0, OperatorLoadoutModel.CamoNamesRu.Length - 1);
            PantsStyle = ClampInt(PantsStyle, 0, OperatorLoadoutModel.PantsStyleNamesRu.Length - 1);
            PantsColor = ClampInt(PantsColor, 0, OperatorLoadoutModel.CamoNamesRu.Length - 1);
            BootsStyle = ClampInt(BootsStyle, 0, OperatorLoadoutModel.BootsStyleNamesRu.Length - 1);
        }

        public OperatorProfile Clone()
        {
            var copy = (OperatorProfile)MemberwiseClone();
            copy.Sanitize();
            return copy;
        }

        private static int ClampInt(int v, int min, int max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }
    }

    public readonly struct OperatorStatSummary
    {
        public readonly float Firepower;      // 0..100
        public readonly float RecoilControl;  // 0..100 (combined)
        public readonly float Accuracy;       // 0..100
        public readonly float Stealth;        // 0..100
        public readonly float Ergonomics;     // 0..100

        // Detailed Tarkov/ABI Gunsmith telemetry (8 primary bars + real physical values)
        public readonly float VerticalRecoilControl;    // 0..100
        public readonly float HorizontalRecoilControl;  // 0..100
        public readonly float WeaponStability;          // 0..100
        public readonly float AdsSpeed;                 // 0..100
        public readonly float AdsTimeMs;                // real ms (e.g. 160..480 ms)
        public readonly float EffectiveRangeM;          // real meters (e.g. 35..950 m)
        public readonly float MuzzleVelocityMs;         // real m/s (e.g. 295..1020 m/s)
        public readonly float TotalMassKg;              // real weapon mass with attachments
        public readonly int ReferencePriceRub;          // build reference cost (₽)

        // Deltas relative to stock weapon
        public readonly float RecoilDelta;
        public readonly float AccuracyDelta;
        public readonly float StealthDelta;
        public readonly float ErgoDelta;
        public readonly float VRecoilDelta;
        public readonly float HRecoilDelta;
        public readonly float StabilityDelta;
        public readonly float AdsDelta;
        public readonly float RangeDeltaM;
        public readonly float VelocityDeltaMs;

        public readonly float EffectiveMaxHp;
        public readonly float MoveSpeedMult;

        public OperatorStatSummary(
            float firepower,
            float recoilControl,
            float accuracy,
            float stealth,
            float ergonomics,
            float recoilDelta,
            float accuracyDelta,
            float stealthDelta,
            float ergoDelta,
            float effectiveMaxHp,
            float moveSpeedMult)
            : this(
                firepower, recoilControl, accuracy, stealth, ergonomics,
                recoilControl, recoilControl, (recoilControl + accuracy) * 0.5f, ergonomics,
                260f, 300f, 780f, 3.6f, 65000,
                recoilDelta, accuracyDelta, stealthDelta, ergoDelta,
                recoilDelta, recoilDelta, recoilDelta * 0.5f, ergoDelta, 0f, 0f,
                effectiveMaxHp, moveSpeedMult)
        {
        }

        public OperatorStatSummary(
            float firepower,
            float recoilControl,
            float accuracy,
            float stealth,
            float ergonomics,
            float verticalRecoilControl,
            float horizontalRecoilControl,
            float weaponStability,
            float adsSpeed,
            float adsTimeMs,
            float effectiveRangeM,
            float muzzleVelocityMs,
            float totalMassKg,
            int referencePriceRub,
            float recoilDelta,
            float accuracyDelta,
            float stealthDelta,
            float ergoDelta,
            float vRecoilDelta,
            float hRecoilDelta,
            float stabilityDelta,
            float adsDelta,
            float rangeDeltaM,
            float velocityDeltaMs,
            float effectiveMaxHp,
            float moveSpeedMult)
        {
            Firepower = firepower;
            RecoilControl = recoilControl;
            Accuracy = accuracy;
            Stealth = stealth;
            Ergonomics = ergonomics;
            VerticalRecoilControl = verticalRecoilControl;
            HorizontalRecoilControl = horizontalRecoilControl;
            WeaponStability = weaponStability;
            AdsSpeed = adsSpeed;
            AdsTimeMs = adsTimeMs;
            EffectiveRangeM = effectiveRangeM;
            MuzzleVelocityMs = muzzleVelocityMs;
            TotalMassKg = totalMassKg;
            ReferencePriceRub = referencePriceRub;
            RecoilDelta = recoilDelta;
            AccuracyDelta = accuracyDelta;
            StealthDelta = stealthDelta;
            ErgoDelta = ergoDelta;
            VRecoilDelta = vRecoilDelta;
            HRecoilDelta = hRecoilDelta;
            StabilityDelta = stabilityDelta;
            AdsDelta = adsDelta;
            RangeDeltaM = rangeDeltaM;
            VelocityDeltaMs = velocityDeltaMs;
            EffectiveMaxHp = effectiveMaxHp;
            MoveSpeedMult = moveSpeedMult;
        }
    }

    public readonly struct OperatorStatDiff
    {
        public readonly float FirepowerDiff;
        public readonly float RecoilDiff;
        public readonly float AccuracyDiff;
        public readonly float StealthDiff;
        public readonly float ErgoDiff;

        public readonly float VRecoilDiff;
        public readonly float HRecoilDiff;
        public readonly float StabilityDiff;
        public readonly float AdsDiff;
        public readonly float RangeDiffM;
        public readonly float VelocityDiffMs;
        public readonly float MassDiffKg;
        public readonly int PriceDiffRub;

        public OperatorStatDiff(float firepower, float recoil, float accuracy, float stealth, float ergo)
            : this(firepower, recoil, accuracy, stealth, ergo, recoil, recoil, 0f, ergo, 0f, 0f, 0f, 0)
        {
        }

        public OperatorStatDiff(
            float firepower,
            float recoil,
            float accuracy,
            float stealth,
            float ergo,
            float vRecoil,
            float hRecoil,
            float stability,
            float ads,
            float rangeM,
            float velocityMs,
            float massKg,
            int priceRub)
        {
            FirepowerDiff = firepower;
            RecoilDiff = recoil;
            AccuracyDiff = accuracy;
            StealthDiff = stealth;
            ErgoDiff = ergo;
            VRecoilDiff = vRecoil;
            HRecoilDiff = hRecoil;
            StabilityDiff = stability;
            AdsDiff = ads;
            RangeDiffM = rangeM;
            VelocityDiffMs = velocityMs;
            MassDiffKg = massKg;
            PriceDiffRub = priceRub;
        }

        public bool HasAnyChange =>
            Math.Abs(FirepowerDiff) >= 0.5f ||
            Math.Abs(RecoilDiff) >= 0.5f ||
            Math.Abs(AccuracyDiff) >= 0.5f ||
            Math.Abs(StealthDiff) >= 0.5f ||
            Math.Abs(ErgoDiff) >= 0.5f ||
            Math.Abs(VRecoilDiff) >= 0.5f ||
            Math.Abs(HRecoilDiff) >= 0.5f ||
            Math.Abs(StabilityDiff) >= 0.5f ||
            Math.Abs(AdsDiff) >= 0.5f ||
            Math.Abs(RangeDiffM) >= 1.0f ||
            Math.Abs(VelocityDiffMs) >= 1.0f;
    }

    public sealed class OperatorPresetStoreData
    {
        public int ActiveSlot = 0;
        public OperatorProfile[] Slots = OperatorLoadoutModel.CreateDefaultPresets();

        public OperatorProfile ActiveProfile
        {
            get
            {
                EnsureSlots();
                return Slots[ActiveSlot];
            }
        }

        public void EnsureSlots()
        {
            if (Slots == null || Slots.Length != OperatorLoadoutModel.PresetSlotCount)
            {
                var defaults = OperatorLoadoutModel.CreateDefaultPresets();
                if (Slots != null)
                {
                    int n = Math.Min(Slots.Length, defaults.Length);
                    for (int i = 0; i < n; i++)
                    {
                        if (Slots[i] != null) defaults[i] = Slots[i];
                    }
                }
                Slots = defaults;
            }
            for (int i = 0; i < Slots.Length; i++)
            {
                if (Slots[i] == null) Slots[i] = OperatorLoadoutModel.CreateDefaultPresets()[i];
                Slots[i].Sanitize();
            }
            if (ActiveSlot < 0 || ActiveSlot >= Slots.Length) ActiveSlot = 0;
        }
    }

    public enum OperatorSlotId
    {
        Helmet = 0,
        Eyewear = 1,
        Earpro = 2,
        Face = 3,
        Top = 4,
        Patch = 5,
        Vest = 6,
        Backpack = 7,
        Belt = 8,
        Gloves = 9,
        Pants = 10,
        Boots = 11
    }

    public readonly struct OperatorSlotMeta
    {
        public readonly OperatorSlotId Id;
        public readonly string IndexLabel;
        public readonly string Code;
        public readonly string NameRu;
        public readonly bool SupportsColor;
        public readonly bool SupportsSubCustomize;

        public OperatorSlotMeta(OperatorSlotId id, string indexLabel, string code, string nameRu, bool supportsColor, bool supportsSubCustomize)
        {
            Id = id;
            IndexLabel = indexLabel;
            Code = code;
            NameRu = nameRu;
            SupportsColor = supportsColor;
            SupportsSubCustomize = supportsSubCustomize;
        }
    }

    public static class OperatorLoadoutModel
    {
        public const int PresetSlotCount = 5;

        public static readonly OperatorSlotMeta[] SlotCatalog =
        {
            new OperatorSlotMeta(OperatorSlotId.Helmet,   "01", "HLM", "Шлем",        true,  true),
            new OperatorSlotMeta(OperatorSlotId.Eyewear,  "02", "EYE", "Очки",        false, false),
            new OperatorSlotMeta(OperatorSlotId.Earpro,   "03", "EAR", "Наушники",    false, false),
            new OperatorSlotMeta(OperatorSlotId.Face,     "04", "FCE", "Маска",       false, false),
            new OperatorSlotMeta(OperatorSlotId.Top,      "05", "TOP", "Форма",       true,  false),
            new OperatorSlotMeta(OperatorSlotId.Patch,    "06", "ARM", "Шеврон",      false, false),
            new OperatorSlotMeta(OperatorSlotId.Vest,     "07", "VST", "Бронежилет",  true,  true),
            new OperatorSlotMeta(OperatorSlotId.Backpack, "08", "PCK", "Рюкзак",      false, true),
            new OperatorSlotMeta(OperatorSlotId.Belt,     "09", "BLT", "Пояс",        false, false),
            new OperatorSlotMeta(OperatorSlotId.Gloves,   "10", "GLV", "Перчатки",    true,  false),
            new OperatorSlotMeta(OperatorSlotId.Pants,    "11", "PNT", "Штаны",       true,  false),
            new OperatorSlotMeta(OperatorSlotId.Boots,    "12", "FTW", "Ботинки",     false, false)
        };

        public static readonly string[] HelmetStyleNamesRu = { "FAST XP High-Cut", "OPS-CORE + Визор", "6Б47 / Алтын", "Кепка / Панама", "Без шлема" };
        public static readonly string[] EyewearStyleNamesRu = { "Баллистические очки", "Тактические Gatorz", "Закрытая маска", "Нет" };
        public static readonly string[] EarproStyleNamesRu = { "Peltor ComTac", "Шлемная гарнитура", "Нет" };
        public static readonly string[] FaceStyleNamesRu = { "Балаклава", "Полумаска / Бафф", "Респиратор", "Открытое лицо" };
        public static readonly string[] TopStyleNamesRu = { "Боевая рубаха G3", "Горка / Парка", "Китель СпН" };
        public static readonly string[] PatchStyleNamesRu = { "IFF Отряд", "Череп / Callsign", "Медкрест", "Нет" };
        public static readonly string[] VestStyleNamesRu = { "Разгрузка Chest Rig", "Плитник JPC 2.0", "6Б45 / FCPC", "Тяжёлый штурм" };
        public static readonly string[] VestPouchPresetNamesRu = { "3× Маг (AR/AK)", "6× Штурм", "DMR / Снайпер", "Пулемёт (Короб)" };
        public static readonly string[] BackpackStyleNamesRu = { "Нет", "Штурмовой 20л", "Медицинский", "Сапёр / РЭБ" };
        public static readonly string[] BeltStyleNamesRu = { "Варбелт с кобурой", "Пояс Bison", "Нет" };
        public static readonly string[] GlovesStyleNamesRu = { "Mechanix Covert", "Усиленные M-Pact", "Без перчаток" };
        public static readonly string[] PantsStyleNamesRu = { "С наколенниками", "Полевые штаны" };
        public static readonly string[] BootsStyleNamesRu = { "Берцы Lowa", "Тяжёлые штурмовые" };

        public static readonly string[] TeamNamesRu =
        {
            "Отряд «Альфа» (Синие)",
            "Отряд «Браво» (Красные)"
        };

        public static readonly string[] RoleNamesRu =
        {
            "Штурмовик",
            "Снайпер",
            "Пулемётчик",
            "Медик",
            "Командир",
            "Гранатомётчик",
            "Оператор БПЛА"
        };

        public static readonly string[] CamoNamesRu =
        {
            "Мультикам (OCP)",
            "ЕМР Цифра (Лес)",
            "Чёрный Спецназ",
            "Пустыня Койот",
            "Зимний Арктика",
            "Олива Тактик",
            "Ranger Green",
            "Городской серый"
        };

        public static readonly string[] ArmorNamesRu =
        {
            "Лёгкий разгруз (105 HP, +10% скор.)",
            "Бронежилет 6Б45 (130 HP, баланс)",
            "Тяжёлый штурм (165 HP, -7% скор.)",
            "Джаггернаут (210 HP, -14% скор.)"
        };

        public static readonly string[] WeaponFinishNamesRu =
        {
            "Заводской металл",
            "Матовый чёрный",
            "FDE Пустыня",
            "Тактическая олива",
            "Лесной камуфляж",
            "Арктический белый"
        };

        public static readonly string[] SidearmIds =
        {
            "g19", "deagle", "aps", "pm", "m9"
        };

        public static readonly string[] SidearmNamesRu =
        {
            "Glock 19 (9×19)",
            "Desert Eagle (.50 AE)",
            "АПС Стечкин (Авто)",
            "ПМ Макаров (9×18)",
            "Beretta M9 (9×19)"
        };

        // Real tactical equipment prices (₽) per slot index
        public static readonly int[] OpticPricesRub = GunsmithModuleModel.Prices(GunsmithModuleModel.Optic, 0, 4200, 26500, 34000, 21000, 19500, 46000, 68000, 32000, 74000, 96000, 245000, 118000, 23500);
        public static readonly int[] MuzzlePricesRub = GunsmithModuleModel.Prices(GunsmithModuleModel.Muzzle, 0, 38000, 62000, 16500, 7500, 41000, 29500, 21000);
        public static readonly int[] LaserPricesRub = GunsmithModuleModel.Prices(GunsmithModuleModel.Laser, 0, 18500, 22000, 31000, 26000);
        public static readonly int[] FlashlightPricesRub = GunsmithModuleModel.Prices(GunsmithModuleModel.Flashlight, 0, 11500, 18000, 21500);
        public static readonly int[] GripPricesRub = GunsmithModuleModel.Prices(GunsmithModuleModel.Grip, 0, 14500, 16000, 24000, 12000, 7800, 15500, 13500);
        public static readonly int[] MagAmmoPricesRub = GunsmithModuleModel.Prices(GunsmithModuleModel.MagAmmo, 0, 14000, 8500, 8500, 16500, 24000, 9500);
        public static readonly int[] BarrelPricesRub = GunsmithModuleModel.Prices(GunsmithModuleModel.Barrel, 0, 24000, 36000, 42000, 31000);
        public static readonly int[] StockPricesRub = GunsmithModuleModel.Prices(GunsmithModuleModel.Stock, 0, 17500, 28500, 34000, 15500, 37000);
        public static readonly int[] HandguardPricesRub = GunsmithModuleModel.Prices(GunsmithModuleModel.Handguard, 0, 19000, 23500, 38500, 27500, 14500);
        public static readonly int[] AccessoryPricesRub = GunsmithModuleModel.Prices(GunsmithModuleModel.Accessory);
        public static readonly int[] FinishPricesRub = { 0, 6000, 8500, 8500, 11000, 9500 };

        public static int GetAttachmentPriceRub(int slotIndex, int optionIndex)
        {
            switch (slotIndex)
            {
                case 0: return SafePrice(OpticPricesRub, optionIndex);
                case 1: return SafePrice(MuzzlePricesRub, optionIndex);
                case 2: return SafePrice(GripPricesRub, optionIndex);
                case 3: return SafePrice(LaserPricesRub, optionIndex);
                case 4: return SafePrice(FlashlightPricesRub, optionIndex);
                case 5: return SafePrice(MagAmmoPricesRub, optionIndex);
                case 6: return SafePrice(FinishPricesRub, optionIndex);
                case 7: return SafePrice(BarrelPricesRub, optionIndex);
                case 8: return SafePrice(StockPricesRub, optionIndex);
                case 9: return SafePrice(HandguardPricesRub, optionIndex);
                case 10: return SafePrice(AccessoryPricesRub, optionIndex);
                default: return 0;
            }
        }

        private static int SafePrice(int[] arr, int idx)
        {
            if (arr == null || idx < 0 || idx >= arr.Length) return 0;
            return arr[idx];
        }

        public static float EvaluateGearWeightKg(OperatorProfile p, float weaponMassKg = 3.5f)
        {
            if (p == null) return weaponMassKg;
            float kg = weaponMassKg + 0.85f; // sidearm + holster baseline
            switch (p.HelmetStyle)
            {
                case 0: kg += 1.25f; break;
                case 1: kg += 1.85f; break;
                case 2: kg += 2.65f; break;
                case 3: kg += 0.18f; break;
            }
            if (p.HasNvg && p.HelmetStyle < 4) kg += 0.58f;
            if (p.EyewearStyle < 3) kg += 0.12f;
            if (p.EarproStyle < 2) kg += 0.36f;
            if (p.FaceStyle == 2) kg += 0.65f;
            else if (p.FaceStyle < 3) kg += 0.08f;

            switch (p.VestStyle)
            {
                case 0: kg += 1.40f; break;
                case 1: kg += 4.80f; break;
                case 2: kg += 7.20f; break;
                case 3: kg += 10.60f; break;
            }
            switch (p.VestPouchPreset)
            {
                case 0: kg += 1.20f; break;
                case 1: kg += 2.40f; break;
                case 2: kg += 1.80f; break;
                case 3: kg += 3.60f; break;
            }
            if (p.HasChestPhone) kg += 0.28f;
            if (p.HasChestRadio) kg += 0.62f;
            if (p.HasIfakPouch) kg += 0.45f;

            switch (p.BackpackStyle)
            {
                case 1: kg += 2.40f; break;
                case 2: kg += 3.10f; break;
                case 3: kg += 4.20f; break;
            }
            if (p.BeltStyle == 0) kg += 1.10f;
            else if (p.BeltStyle == 1) kg += 0.65f;

            kg += p.GrenadeCount * 0.42f;
            if (p.HasRiotShield) kg += 8.50f;
            if (p.HasFpvDrone) kg += 1.95f;
            if (p.HasAtgm) kg += 11.40f;
            return (float)Math.Round(kg, 1);
        }

        public static string[] GetSlotOptions(OperatorSlotId slot)
        {
            switch (slot)
            {
                case OperatorSlotId.Helmet: return HelmetStyleNamesRu;
                case OperatorSlotId.Eyewear: return EyewearStyleNamesRu;
                case OperatorSlotId.Earpro: return EarproStyleNamesRu;
                case OperatorSlotId.Face: return FaceStyleNamesRu;
                case OperatorSlotId.Top: return TopStyleNamesRu;
                case OperatorSlotId.Patch: return PatchStyleNamesRu;
                case OperatorSlotId.Vest: return VestStyleNamesRu;
                case OperatorSlotId.Backpack: return BackpackStyleNamesRu;
                case OperatorSlotId.Belt: return BeltStyleNamesRu;
                case OperatorSlotId.Gloves: return GlovesStyleNamesRu;
                case OperatorSlotId.Pants: return PantsStyleNamesRu;
                case OperatorSlotId.Boots: return BootsStyleNamesRu;
                default: return Array.Empty<string>();
            }
        }

        public static int GetSlotValue(OperatorProfile p, OperatorSlotId slot)
        {
            if (p == null) return 0;
            switch (slot)
            {
                case OperatorSlotId.Helmet: return p.HelmetStyle;
                case OperatorSlotId.Eyewear: return p.EyewearStyle;
                case OperatorSlotId.Earpro: return p.EarproStyle;
                case OperatorSlotId.Face: return p.FaceStyle;
                case OperatorSlotId.Top: return p.TopStyle;
                case OperatorSlotId.Patch: return p.PatchStyle;
                case OperatorSlotId.Vest: return p.VestStyle;
                case OperatorSlotId.Backpack: return p.BackpackStyle;
                case OperatorSlotId.Belt: return p.BeltStyle;
                case OperatorSlotId.Gloves: return p.GlovesStyle;
                case OperatorSlotId.Pants: return p.PantsStyle;
                case OperatorSlotId.Boots: return p.BootsStyle;
                default: return 0;
            }
        }

        public static void SetSlotValue(OperatorProfile p, OperatorSlotId slot, int value)
        {
            if (p == null) return;
            switch (slot)
            {
                case OperatorSlotId.Helmet: p.HelmetStyle = value; break;
                case OperatorSlotId.Eyewear: p.EyewearStyle = value; break;
                case OperatorSlotId.Earpro: p.EarproStyle = value; break;
                case OperatorSlotId.Face: p.FaceStyle = value; break;
                case OperatorSlotId.Top: p.TopStyle = value; break;
                case OperatorSlotId.Patch: p.PatchStyle = value; break;
                case OperatorSlotId.Vest:
                    p.VestStyle = ClampF(value, 0, 3) >= 0 ? value : 0;
                    p.ArmorTier = p.VestStyle;
                    break;
                case OperatorSlotId.Backpack: p.BackpackStyle = value; break;
                case OperatorSlotId.Belt: p.BeltStyle = value; break;
                case OperatorSlotId.Gloves: p.GlovesStyle = value; break;
                case OperatorSlotId.Pants: p.PantsStyle = value; break;
                case OperatorSlotId.Boots: p.BootsStyle = value; break;
            }
            p.Sanitize();
        }

        public static int GetSlotColor(OperatorProfile p, OperatorSlotId slot)
        {
            if (p == null) return 0;
            switch (slot)
            {
                case OperatorSlotId.Helmet: return p.HelmetColor;
                case OperatorSlotId.Top: return p.CamoIndex;
                case OperatorSlotId.Vest: return p.VestColor;
                case OperatorSlotId.Gloves: return p.GlovesColor;
                case OperatorSlotId.Pants: return p.PantsColor;
                default: return p.CamoIndex;
            }
        }

        public static void SetSlotColor(OperatorProfile p, OperatorSlotId slot, int colorIdx)
        {
            if (p == null) return;
            switch (slot)
            {
                case OperatorSlotId.Helmet: p.HelmetColor = colorIdx; break;
                case OperatorSlotId.Top: p.CamoIndex = colorIdx; break;
                case OperatorSlotId.Vest: p.VestColor = colorIdx; break;
                case OperatorSlotId.Gloves: p.GlovesColor = colorIdx; break;
                case OperatorSlotId.Pants: p.PantsColor = colorIdx; break;
            }
            p.Sanitize();
        }

        public static string GetSlotValueLabel(OperatorProfile p, OperatorSlotId slot)
        {
            string[] opts = GetSlotOptions(slot);
            int idx = GetSlotValue(p, slot);
            if (opts.Length == 0) return "";
            if (idx < 0 || idx >= opts.Length) idx = 0;
            return opts[idx];
        }

        public static string FormatPriceRub(int price)
        {
            return price.ToString("N0", CultureInfo.InvariantCulture).Replace(',', ' ') + " ₽";
        }

        public static OperatorProfile[] CreateDefaultPresets()
        {
            return new[]
            {
                new OperatorProfile
                {
                    PresetName = "1. Штурм Альфа",
                    Callsign = "ПРИЗРАК-01",
                    Team = 0,
                    RoleIndex = 0,
                    CamoIndex = 0,
                    ArmorTier = 1,
                    PrimaryWeaponId = "ak12",
                    SidearmWeaponId = "g19",
                    WeaponFinishIndex = 0,
                    Optic = 3,      // EOTech
                    Muzzle = 1,     // SOCOM
                    Laser = 1,      // PEQ-15
                    Flashlight = 1, // SureFire
                    Grip = 0,       // None (GP-25 occupies the lower rail)
                    MagAmmo = 1,    // Extended
                    Barrel = 0,     // Stock AK-12 barrel
                    Stock = 0,      // Stock black folding AK-12 stock (avoid FDE AR buffer clash)
                    Handguard = 0,  // Stock AK-12 handguard (clean fit with GP-25)
                    LaserOn = true,
                    FlashlightOn = false,
                    GrenadeCount = 3,
                    HasNvg = true,
                    HasUnderbarrelGp25 = true
                },
                new OperatorProfile
                {
                    PresetName = "2. Спецназ Тихий",
                    Callsign = "ТЕНЬ-02",
                    Team = 0,
                    RoleIndex = 0,
                    CamoIndex = 2,
                    ArmorTier = 0,
                    PrimaryWeaponId = "asval",
                    SidearmWeaponId = "aps",
                    WeaponFinishIndex = 1,
                    Optic = 4,      // OKP-7
                    Muzzle = 0,     // Stock (integral suppressor)
                    Laser = 2,      // Perst-4 Green
                    Flashlight = 0,
                    Grip = 2,       // Angled AFG
                    MagAmmo = 4,    // Subsonic
                    Barrel = 0,     // Integral suppressed barrel
                    Stock = 0,      // Stock AS Val wire folding stock
                    Handguard = 0,  // Keep integral suppressor clean (no free-float sleeve)
                    LaserOn = true,
                    FlashlightOn = false,
                    GrenadeCount = 2,
                    HasNvg = true
                },
                new OperatorProfile
                {
                    PresetName = "3. Снайпер",
                    Callsign = "СОКОЛ-03",
                    Team = 0,
                    RoleIndex = 1,
                    CamoIndex = 1,
                    ArmorTier = 0,
                    PrimaryWeaponId = "awm",
                    SidearmWeaponId = "g19",
                    WeaponFinishIndex = 3,
                    Optic = 10,     // Nightforce 4-16x
                    Muzzle = 2,     // Heavy Suppressor
                    Laser = 0,
                    Flashlight = 0,
                    Grip = 3,       // Bipod
                    MagAmmo = 0,
                    Barrel = 0,     // Stock match barrel (avoid excessive length with Heavy Suppressor)
                    Stock = 3,      // Sniper CheekRest (olive matches finish)
                    Handguard = 0,  // Keep solid AWM chassis (no free-float sleeve)
                    LaserOn = false,
                    FlashlightOn = false,
                    GrenadeCount = 2,
                    HasNvg = true,
                    HasFpvDrone = true
                },
                new OperatorProfile
                {
                    PresetName = "4. Пулемётчик",
                    Callsign = "МОЛОТ-04",
                    Team = 0,
                    RoleIndex = 2,
                    CamoIndex = 5,
                    ArmorTier = 2,
                    PrimaryWeaponId = "pkp",
                    SidearmWeaponId = "deagle",
                    WeaponFinishIndex = 0,
                    Optic = 6,      // ACOG 4x
                    Muzzle = 3,     // DTK Comp
                    Laser = 1,      // PEQ-15
                    Flashlight = 0,
                    Grip = 0,       // None (PKP already has integral bipod in .dwmesh)
                    MagAmmo = 1,    // Extended
                    Barrel = 0,     // Stock ribbed PKP barrel with carry handle
                    Stock = 0,      // Stock PKP buttstock (no FDE AR buffer tube)
                    Handguard = 0,  // Stock PKP furniture (no AR Quad-Rail)
                    LaserOn = true,
                    FlashlightOn = false,
                    GrenadeCount = 4,
                    HasNvg = false
                },
                new OperatorProfile
                {
                    PresetName = "5. CQB Щитовик",
                    Callsign = "БАСТИОН-05",
                    Team = 0,
                    RoleIndex = 0,
                    CamoIndex = 2,
                    ArmorTier = 3,
                    PrimaryWeaponId = "mp7",
                    SidearmWeaponId = "deagle",
                    WeaponFinishIndex = 1,
                    Optic = 2,      // Micro T-2
                    Muzzle = 0,     // Stock compact muzzle (no oversized rifle SOCOM)
                    Laser = 0,      // Keep compact SMG silhouette clean
                    Flashlight = 1, // Compact SureFire light
                    Grip = 0,       // Stock folding foregrip
                    MagAmmo = 1,    // Extended SMG mag
                    Barrel = 0,     // Stock MP7 barrel
                    Stock = 0,      // Stock telescoping wire stock
                    Handguard = 0,  // Monolithic MP7 body (no AR M-LOK)
                    LaserOn = false,
                    FlashlightOn = true,
                    GrenadeCount = 4,
                    HasNvg = true,
                    HasRiotShield = true
                }
            };
        }

        /// <summary>Selected option by gunsmith slot number. -1 for an unknown slot.</summary>
        public static int SlotOption(OperatorProfile p, int slot)
        {
            switch (slot)
            {
                case GunsmithModuleModel.Optic: return p.Optic;
                case GunsmithModuleModel.Muzzle: return p.Muzzle;
                case GunsmithModuleModel.Grip: return p.Grip;
                case GunsmithModuleModel.Laser: return p.Laser;
                case GunsmithModuleModel.Flashlight: return p.Flashlight;
                case GunsmithModuleModel.MagAmmo: return p.MagAmmo;
                case GunsmithModuleModel.Finish: return p.WeaponFinishIndex;
                case GunsmithModuleModel.Barrel: return p.Barrel;
                case GunsmithModuleModel.Stock: return p.Stock;
                case GunsmithModuleModel.Handguard: return p.Handguard;
                case GunsmithModuleModel.Accessory: return p.Accessory;
                default: return -1;
            }
        }

        public static OperatorStatSummary EvaluateStats(
            OperatorProfile p,
            float baseMuzzleVelocity = 780f,
            float baseRecoil = 1.0f,
            float baseDispersion = 2.0f,
            float baseMass = 3.5f,
            bool baseSuppressed = false)
        {
            if (p == null) p = new OperatorProfile();

            float baseFirepower = ClampF((baseMuzzleVelocity / 950f) * 75f + (baseRecoil > 1.2f ? 15f : 5f), 20f, 95f);
            float baseVRecoil = ClampF(82f - baseRecoil * 28f, 15f, 92f);
            float baseHRecoil = ClampF(86f - baseRecoil * 24f, 18f, 94f);
            float baseAccuracy = ClampF(90f - baseDispersion * 16f, 18f, 95f);
            float baseStealth = baseSuppressed ? 82f : 26f;
            float baseErgo = ClampF(88f - baseMass * 7.5f, 18f, 94f);
            float baseStability = ClampF(46f + baseMass * 5.2f - baseRecoil * 9f, 18f, 88f);
            float baseAds = ClampF(92f - baseMass * 8.2f, 18f, 96f);
            float baseRangeM = ClampF(baseMuzzleVelocity * 0.44f - baseDispersion * 22f, 35f, 850f);

            float vRecoilDelta = 0f;
            float hRecoilDelta = 0f;
            float accDelta = 0f;
            float stealthDelta = 0f;
            float ergoDelta = 0f;
            float stabDelta = 0f;
            float adsDelta = 0f;
            float rangeDeltaM = 0f;
            float velMult = 1.0f;
            float massDelta = 0f;

            // Optic effects (real zoom/eye-relief/weight)
            if (p.Optic == 1) { accDelta += 3f; ergoDelta += 2f; adsDelta += 2f; massDelta += 0.04f; }
            else if (p.Optic >= 2 && p.Optic <= 5) { accDelta += 8f; ergoDelta += 4f; adsDelta += 5f; rangeDeltaM += 20f; massDelta += 0.16f; }
            else if (p.Optic >= 6 && p.Optic <= 8) { accDelta += 14f; ergoDelta -= 4f; adsDelta -= 6f; stabDelta += 4f; rangeDeltaM += 95f; massDelta += 0.44f; }
            else if (p.Optic == 13) { accDelta += 7f; ergoDelta += 6f; adsDelta += 6f; rangeDeltaM += 15f; massDelta += 0.12f; }
            else if (p.Optic >= 9 && p.Optic <= 12) { accDelta += 20f; ergoDelta -= 9f; adsDelta -= 12f; stabDelta += 6f; rangeDeltaM += 185f; massDelta += 0.68f; }

            // Muzzle effects (matches WeaponModSystem multipliers!)
            switch (p.Muzzle)
            {
                case 1: // SOCOM
                    vRecoilDelta += 10f; hRecoilDelta += 10f; stealthDelta += 42f; ergoDelta -= 4f; adsDelta -= 4f;
                    stabDelta += 3f; rangeDeltaM += 15f; massDelta += 0.35f;
                    break;
                case 2: // Heavy Suppressor
                    vRecoilDelta += 15f; hRecoilDelta += 13f; accDelta += 4f; stealthDelta += 56f; ergoDelta -= 8f; adsDelta -= 8f;
                    stabDelta += 5f; velMult *= 1.05f; rangeDeltaM += 35f; massDelta += 0.55f;
                    break;
                case 3: // DTK Compensator
                    vRecoilDelta += 24f; hRecoilDelta += 20f; accDelta += 5f; stealthDelta -= 10f; adsDelta -= 1f;
                    stabDelta += 8f; massDelta += 0.12f;
                    break;
                case 4: // Flash Hider
                    vRecoilDelta += 6f; hRecoilDelta += 6f; accDelta += 2f; stealthDelta += 12f; massDelta += 0.08f;
                    break;
                case 5: // Box suppressor
                    vRecoilDelta += 12f; hRecoilDelta += 11f; accDelta += 2f; stealthDelta += 48f; ergoDelta -= 6f; adsDelta -= 6f; massDelta += 0.42f;
                    break;
                case 6: // Compact suppressor
                    vRecoilDelta += 5f; hRecoilDelta += 5f; stealthDelta += 30f; ergoDelta -= 1f; adsDelta -= 1f; massDelta += 0.22f;
                    break;
                case 7: // Three-port brake
                    vRecoilDelta += 29f; hRecoilDelta += 18f; stealthDelta -= 16f; adsDelta -= 2f; stabDelta += 6f; massDelta += 0.18f;
                    break;
            }

            // Laser & Flashlight
            if (p.Laser > 0) { accDelta += 7f; stabDelta += 6f; ergoDelta -= 2f; adsDelta -= 1f; massDelta += 0.18f; }
            if (p.Flashlight > 0) { ergoDelta -= 2f; adsDelta -= 2f; massDelta += 0.20f; }

            // Grip / Bipod (matches WeaponModSystem!)
            switch (p.Grip)
            {
                case 1: // Vertical
                    vRecoilDelta += 18f; hRecoilDelta += 14f; accDelta += 3f; ergoDelta += 3f; stabDelta += 10f; massDelta += 0.14f;
                    break;
                case 2: // Angled AFG
                    vRecoilDelta += 6f; hRecoilDelta += 8f; ergoDelta += 12f; adsDelta += 14f; stabDelta += 5f; massDelta += 0.09f;
                    break;
                case 4: // Stubby
                    vRecoilDelta += 12f; hRecoilDelta += 10f; stabDelta += 7f; ergoDelta += 5f; massDelta += 0.085f;
                    break;
                case 5: // Hand stop
                    vRecoilDelta += 4f; hRecoilDelta += 5f; accDelta += 4f; ergoDelta += 8f; massDelta += 0.035f;
                    break;
                case 6: // Skeleton vertical
                    vRecoilDelta += 14f; hRecoilDelta += 12f; ergoDelta += 5f; stabDelta += 7f; massDelta += 0.07f;
                    break;
                case 7: // Compact angled
                    vRecoilDelta += 5f; hRecoilDelta += 9f; ergoDelta += 9f; adsDelta += 9f; massDelta += 0.06f;
                    break;
                case 3: // Bipod
                    vRecoilDelta += 22f; hRecoilDelta += 18f; accDelta += 10f; ergoDelta -= 7f; adsDelta -= 8f;
                    stabDelta += 18f; rangeDeltaM += 40f; massDelta += 0.45f;
                    break;
            }

            // Mag & Ammo
            switch (p.MagAmmo)
            {
                case 1: ergoDelta -= 6f; adsDelta -= 6f; stabDelta -= 2f; massDelta += 0.34f; break;
                case 2:
                case 3: accDelta += 1f; break;
                case 4: // Subsonic Stealth
                    stealthDelta += 18f; vRecoilDelta += 8f; hRecoilDelta += 8f; velMult *= 0.68f; rangeDeltaM -= 75f;
                    break;
                case 5: // Armor piercing
                    velMult *= 1.07f; rangeDeltaM += 30f; vRecoilDelta -= 4f; hRecoilDelta -= 3f;
                    break;
                case 6: // Speed magazine
                    ergoDelta += 5f; adsDelta += 3f; massDelta -= 0.06f;
                    break;
            }

            // Barrel (real physical ballistics in WeaponModSystem!)
            switch (p.Barrel)
            {
                case 1: // Short CQB
                    ergoDelta += 11f; adsDelta += 12f; vRecoilDelta -= 6f; hRecoilDelta -= 5f; accDelta -= 5f;
                    velMult *= 0.90f; rangeDeltaM -= 45f; massDelta -= 0.32f;
                    break;
                case 2: // Heavy Long
                    velMult *= 1.09f; accDelta += 9f; vRecoilDelta += 8f; hRecoilDelta += 7f; stabDelta += 8f;
                    ergoDelta -= 8f; adsDelta -= 9f; rangeDeltaM += 70f; massDelta += 0.48f;
                    break;
                case 3: // Fluted Match
                    velMult *= 1.04f; accDelta += 7f; vRecoilDelta += 4f; hRecoilDelta += 5f; stabDelta += 4f;
                    ergoDelta += 2f; adsDelta += 2f; rangeDeltaM += 35f; massDelta -= 0.08f;
                    break;
                case 4: // Shrouded
                    vRecoilDelta += 10f; hRecoilDelta += 6f; stabDelta += 6f; accDelta += 2f; ergoDelta -= 4f; adsDelta -= 4f; massDelta += 0.30f;
                    break;
            }

            // Stock (real physical recoil/stability/ADS in WeaponModSystem!)
            switch (p.Stock)
            {
                case 1: // Skeleton Folding CQB
                    ergoDelta += 10f; adsDelta += 11f; vRecoilDelta -= 5f; hRecoilDelta -= 6f; stabDelta -= 4f; massDelta -= 0.24f;
                    break;
                case 2: // Tactical Buffer
                    vRecoilDelta += 12f; hRecoilDelta += 13f; stabDelta += 11f; ergoDelta += 2f; adsDelta += 2f; massDelta += 0.14f;
                    break;
                case 3: // Sniper CheekRest
                    accDelta += 8f; vRecoilDelta += 8f; hRecoilDelta += 10f; stabDelta += 16f; ergoDelta -= 5f; adsDelta -= 6f;
                    rangeDeltaM += 30f; massDelta += 0.28f;
                    break;
                case 4: // Wire PDW
                    ergoDelta += 13f; adsDelta += 13f; vRecoilDelta -= 7f; hRecoilDelta -= 7f; stabDelta -= 5f; massDelta -= 0.32f;
                    break;
                case 5: // Adjustable DMR
                    accDelta += 6f; vRecoilDelta += 13f; hRecoilDelta += 11f; stabDelta += 13f; ergoDelta -= 3f; adsDelta -= 4f; massDelta += 0.22f;
                    break;
            }

            // Handguard (real ergonomics/recoil/stability in WeaponModSystem!)
            switch (p.Handguard)
            {
                case 1: // Lightweight M-LOK
                    ergoDelta += 8f; adsDelta += 7f; hRecoilDelta += 3f; massDelta -= 0.18f;
                    break;
                case 2: // Tactical Quad-Rail
                    vRecoilDelta += 6f; hRecoilDelta += 9f; stabDelta += 9f; ergoDelta -= 3f; adsDelta -= 3f; massDelta += 0.22f;
                    break;
                case 3: // Carbon Free-Float
                    accDelta += 6f; ergoDelta += 6f; adsDelta += 5f; stabDelta += 6f; hRecoilDelta += 5f; rangeDeltaM += 20f; massDelta -= 0.14f;
                    break;
                case 4: // Skeleton frame
                    ergoDelta += 11f; adsDelta += 9f; stabDelta -= 1f; massDelta -= 0.24f;
                    break;
                case 5: // Ribbed polymer
                    vRecoilDelta += 4f; hRecoilDelta += 6f; stabDelta += 5f; ergoDelta += 3f; massDelta += 0.05f;
                    break;
            }

            // Catalogue modules: the bars are derived from the multipliers the rifle really gets.
            for (int slot = 0; slot < GunsmithModuleModel.SlotCount; slot++)
            {
                GunsmithModule m = GunsmithModuleModel.Find(slot, SlotOption(p, slot));
                if (m == null) continue;
                float recoil = (1f - m.Recoil) * 85f, spread = 1f - m.Dispersion, handling = 1f - m.Handling;
                vRecoilDelta += recoil; hRecoilDelta += recoil * 0.8f;
                accDelta += spread * 60f + m.SightAccuracy;
                stealthDelta += (1f - m.Loudness) * 68f;
                ergoDelta += handling * 67f - m.MassKg * 14f + (1f - m.Reload) * 20f + m.SightErgo;
                adsDelta += handling * 78f - m.MassKg * 14f + m.SightErgo;
                stabDelta += (1f - m.Recoil) * 40f + spread * 50f;
                rangeDeltaM += spread * 150f + m.SightRangeM;
                velMult *= m.Velocity;
                massDelta += m.MassKg;
            }

            // Armor tier stats (affects operator HP, movement speed, and handling ergonomics)
            float maxHp = 130f;
            float speedMult = 1.0f;
            switch (p.ArmorTier)
            {
                case 0: maxHp = 105f; speedMult = 1.10f; ergoDelta += 6f; break;
                case 1: maxHp = 130f; speedMult = 1.00f; break;
                case 2: maxHp = 165f; speedMult = 0.93f; ergoDelta -= 5f; break;
                case 3: maxHp = 210f; speedMult = 0.86f; ergoDelta -= 10f; break;
            }

            float recoilDelta = (vRecoilDelta + hRecoilDelta) * 0.5f;
            float finalVRecoil = ClampF(baseVRecoil + vRecoilDelta, 5f, 100f);
            float finalHRecoil = ClampF(baseHRecoil + hRecoilDelta, 5f, 100f);
            float finalRecoilCtrl = (finalVRecoil + finalHRecoil) * 0.5f;
            float finalAcc = ClampF(baseAccuracy + accDelta, 5f, 100f);
            float finalStealth = ClampF(baseStealth + stealthDelta, 5f, 100f);
            float finalErgo = ClampF(baseErgo + ergoDelta, 5f, 100f);
            float finalStab = ClampF(baseStability + stabDelta, 5f, 100f);
            float finalAds = ClampF(baseAds + adsDelta + (ergoDelta * 0.25f), 5f, 100f);
            float adsTimeMs = ClampF(460f - finalAds * 3.1f, 135f, 480f);
            float finalVel = ClampF(baseMuzzleVelocity * velMult, 210f, 1250f);
            float velDelta = finalVel - baseMuzzleVelocity;
            float finalRangeM = ClampF(baseRangeM + rangeDeltaM + (velDelta * 0.25f), 25f, 1200f);
            float totalMassKg = ClampF(baseMass + massDelta, 0.65f, 15.0f);

            int baseWeaponPrice = (int)ClampF(38000f + baseMuzzleVelocity * 42f + (baseRecoil > 1.25f ? 28000f : 0f), 22000f, 145000f);
            int refPrice = baseWeaponPrice
                + SafePrice(OpticPricesRub, p.Optic)
                + SafePrice(MuzzlePricesRub, p.Muzzle)
                + SafePrice(LaserPricesRub, p.Laser)
                + SafePrice(FlashlightPricesRub, p.Flashlight)
                + SafePrice(GripPricesRub, p.Grip)
                + SafePrice(MagAmmoPricesRub, p.MagAmmo)
                + SafePrice(BarrelPricesRub, p.Barrel)
                + SafePrice(StockPricesRub, p.Stock)
                + SafePrice(HandguardPricesRub, p.Handguard)
                + SafePrice(AccessoryPricesRub, p.Accessory)
                + SafePrice(FinishPricesRub, p.WeaponFinishIndex);

            return new OperatorStatSummary(
                ClampF(baseFirepower + (velDelta > 0f ? velDelta * 0.04f : velDelta * 0.025f), 5f, 100f),
                finalRecoilCtrl,
                finalAcc,
                finalStealth,
                finalErgo,
                finalVRecoil,
                finalHRecoil,
                finalStab,
                finalAds,
                adsTimeMs,
                finalRangeM,
                finalVel,
                totalMassKg,
                refPrice,
                recoilDelta,
                accDelta,
                stealthDelta,
                ergoDelta,
                vRecoilDelta,
                hRecoilDelta,
                stabDelta,
                adsDelta,
                finalRangeM - baseRangeM,
                velDelta,
                maxHp,
                speedMult);
        }

        /// <summary>
        /// Compact, shareable Weapon Assembly Build Code (e.g. "AK12-311011-0210").
        /// Encodes PrimaryWeaponId + all 10 Gunsmith attachment indices cleanly.
        /// </summary>
        public static string EncodeBuildCode(OperatorProfile p)
        {
            if (p == null) return "AK12-000000-0000";
            string wid = string.IsNullOrWhiteSpace(p.PrimaryWeaponId) ? "ak12" : p.PrimaryWeaponId.Trim().ToUpperInvariant();
            char opticCh = ToHexDigit(p.Optic);
            return $"{wid}-{opticCh}{ToHexDigit(p.Muzzle)}{ToHexDigit(p.Grip)}{ToHexDigit(p.Laser)}{ToHexDigit(p.Flashlight)}{ToHexDigit(p.MagAmmo)}-{ToHexDigit(p.Barrel)}{ToHexDigit(p.Stock)}{ToHexDigit(p.Handguard)}{ToHexDigit(p.WeaponFinishIndex)}{(p.Accessory > 0 ? ToHexDigit(p.Accessory).ToString() : "")}";
        }

        public static bool TryApplyBuildCode(string code, OperatorProfile target, Func<string, bool> weaponValidator = null)
        {
            if (string.IsNullOrWhiteSpace(code) || target == null) return false;
            string[] parts = code.Trim().Split('-');
            if (parts.Length < 2) return false;

            string wid = parts[0].Trim().ToLowerInvariant();
            string g1 = parts[1].Trim().ToUpperInvariant();
            string g2 = parts.Length >= 3 ? parts[2].Trim().ToUpperInvariant() : "0000";

            if (string.IsNullOrEmpty(wid) || g1.Length < 6) return false;
            if (weaponValidator != null && !weaponValidator(wid)) return false;

            if (!TryFromHexDigit(g1[0], out int optic)
                || !TryFromHexDigit(g1[1], out int muzzle)
                || !TryFromHexDigit(g1[2], out int grip)
                || !TryFromHexDigit(g1[3], out int laser)
                || !TryFromHexDigit(g1[4], out int flash)
                || !TryFromHexDigit(g1[5], out int mag))
            {
                return false;
            }

            int barrel = 0, stock = 0, handguard = 0, finish = 0, accessory = 0;
            if (g2.Length >= 1) TryFromHexDigit(g2[0], out barrel);
            if (g2.Length >= 2) TryFromHexDigit(g2[1], out stock);
            if (g2.Length >= 3) TryFromHexDigit(g2[2], out handguard);
            if (g2.Length >= 4) TryFromHexDigit(g2[3], out finish);
            if (g2.Length >= 5) TryFromHexDigit(g2[4], out accessory);

            target.PrimaryWeaponId = wid;
            target.Optic = optic;
            target.Muzzle = muzzle;
            target.Grip = grip;
            if (grip > 0) target.HasUnderbarrelGp25 = false;
            target.Laser = laser;
            target.Flashlight = flash;
            target.MagAmmo = mag;
            target.Barrel = barrel;
            target.Stock = stock;
            target.Handguard = handguard;
            target.Accessory = accessory;
            target.WeaponFinishIndex = finish;
            target.LaserOn = laser > 0;
            target.FlashlightOn = flash > 0;
            target.Sanitize();
            return true;
        }

        private static char ToHexDigit(int v)
        {
            int c = v < 0 ? 0 : (v > 35 ? 35 : v); // 0..F as before, G..Z for the larger catalogue
            return c < 10 ? (char)('0' + c) : (char)('A' + (c - 10));
        }

        private static bool TryFromHexDigit(char c, out int val)
        {
            if (c >= '0' && c <= '9') { val = c - '0'; return true; }
            if (c >= 'A' && c <= 'Z') { val = 10 + (c - 'A'); return true; }
            if (c >= 'a' && c <= 'z') { val = 10 + (c - 'a'); return true; }
            val = 0;
            return false;
        }

        /// <summary>
        /// Compact, dependency-free key=value INI-like serializer (immune to Unity JsonUtility stripping).
        /// </summary>
        public static string SerializeStore(OperatorPresetStoreData data)
        {
            if (data == null) data = new OperatorPresetStoreData();
            data.EnsureSlots();

            var sb = new StringBuilder(1280);
            sb.AppendLine("version=2");
            sb.Append("active_slot=").AppendLine(data.ActiveSlot.ToString(CultureInfo.InvariantCulture));
            for (int i = 0; i < data.Slots.Length; i++)
            {
                OperatorProfile p = data.Slots[i];
                sb.Append("[slot_").Append(i).AppendLine("]");
                sb.Append("preset_name=").AppendLine(Escape(p.PresetName));
                sb.Append("callsign=").AppendLine(Escape(p.Callsign));
                sb.Append("team=").AppendLine(p.Team.ToString(CultureInfo.InvariantCulture));
                sb.Append("role=").AppendLine(p.RoleIndex.ToString(CultureInfo.InvariantCulture));
                sb.Append("camo=").AppendLine(p.CamoIndex.ToString(CultureInfo.InvariantCulture));
                sb.Append("armor=").AppendLine(p.ArmorTier.ToString(CultureInfo.InvariantCulture));
                sb.Append("primary=").AppendLine(Escape(p.PrimaryWeaponId));
                sb.Append("sidearm=").AppendLine(Escape(p.SidearmWeaponId));
                sb.Append("finish=").AppendLine(p.WeaponFinishIndex.ToString(CultureInfo.InvariantCulture));
                sb.Append("optic=").AppendLine(p.Optic.ToString(CultureInfo.InvariantCulture));
                sb.Append("muzzle=").AppendLine(p.Muzzle.ToString(CultureInfo.InvariantCulture));
                sb.Append("laser=").AppendLine(p.Laser.ToString(CultureInfo.InvariantCulture));
                sb.Append("flashlight=").AppendLine(p.Flashlight.ToString(CultureInfo.InvariantCulture));
                sb.Append("grip=").AppendLine(p.Grip.ToString(CultureInfo.InvariantCulture));
                sb.Append("mag_ammo=").AppendLine(p.MagAmmo.ToString(CultureInfo.InvariantCulture));
                sb.Append("barrel=").AppendLine(p.Barrel.ToString(CultureInfo.InvariantCulture));
                sb.Append("stock=").AppendLine(p.Stock.ToString(CultureInfo.InvariantCulture));
                sb.Append("handguard=").AppendLine(p.Handguard.ToString(CultureInfo.InvariantCulture));
                sb.Append("accessory=").AppendLine(p.Accessory.ToString(CultureInfo.InvariantCulture));
                sb.Append("laser_on=").AppendLine(p.LaserOn ? "1" : "0");
                sb.Append("flashlight_on=").AppendLine(p.FlashlightOn ? "1" : "0");
                sb.Append("thermal_palette=").AppendLine(p.ThermalPalette.ToString(CultureInfo.InvariantCulture));
                sb.Append("grenades=").AppendLine(p.GrenadeCount.ToString(CultureInfo.InvariantCulture));
                sb.Append("nvg=").AppendLine(p.HasNvg ? "1" : "0");
                sb.Append("gp25=").AppendLine(p.HasUnderbarrelGp25 ? "1" : "0");
                sb.Append("shield=").AppendLine(p.HasRiotShield ? "1" : "0");
                sb.Append("fpv=").AppendLine(p.HasFpvDrone ? "1" : "0");
                sb.Append("atgm=").AppendLine(p.HasAtgm ? "1" : "0");
                sb.Append("auto_spawn=").AppendLine(p.AutoSpawnOnBattleStart ? "1" : "0");
                sb.Append("helmet_style=").AppendLine(p.HelmetStyle.ToString(CultureInfo.InvariantCulture));
                sb.Append("helmet_color=").AppendLine(p.HelmetColor.ToString(CultureInfo.InvariantCulture));
                sb.Append("eyewear_style=").AppendLine(p.EyewearStyle.ToString(CultureInfo.InvariantCulture));
                sb.Append("earpro_style=").AppendLine(p.EarproStyle.ToString(CultureInfo.InvariantCulture));
                sb.Append("face_style=").AppendLine(p.FaceStyle.ToString(CultureInfo.InvariantCulture));
                sb.Append("top_style=").AppendLine(p.TopStyle.ToString(CultureInfo.InvariantCulture));
                sb.Append("patch_style=").AppendLine(p.PatchStyle.ToString(CultureInfo.InvariantCulture));
                sb.Append("vest_style=").AppendLine(p.VestStyle.ToString(CultureInfo.InvariantCulture));
                sb.Append("vest_color=").AppendLine(p.VestColor.ToString(CultureInfo.InvariantCulture));
                sb.Append("vest_pouch=").AppendLine(p.VestPouchPreset.ToString(CultureInfo.InvariantCulture));
                sb.Append("chest_phone=").AppendLine(p.HasChestPhone ? "1" : "0");
                sb.Append("chest_radio=").AppendLine(p.HasChestRadio ? "1" : "0");
                sb.Append("ifak_pouch=").AppendLine(p.HasIfakPouch ? "1" : "0");
                sb.Append("backpack_style=").AppendLine(p.BackpackStyle.ToString(CultureInfo.InvariantCulture));
                sb.Append("belt_style=").AppendLine(p.BeltStyle.ToString(CultureInfo.InvariantCulture));
                sb.Append("gloves_style=").AppendLine(p.GlovesStyle.ToString(CultureInfo.InvariantCulture));
                sb.Append("gloves_color=").AppendLine(p.GlovesColor.ToString(CultureInfo.InvariantCulture));
                sb.Append("pants_style=").AppendLine(p.PantsStyle.ToString(CultureInfo.InvariantCulture));
                sb.Append("pants_color=").AppendLine(p.PantsColor.ToString(CultureInfo.InvariantCulture));
                sb.Append("boots_style=").AppendLine(p.BootsStyle.ToString(CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        public static OperatorPresetStoreData DeserializeStore(string text)
        {
            var data = new OperatorPresetStoreData();
            data.EnsureSlots();
            if (string.IsNullOrWhiteSpace(text)) return data;

            int currentSlot = -1;
            string[] lines = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0 || line[0] == '#') continue;

                if (line.StartsWith("[slot_") && line.EndsWith("]"))
                {
                    string numStr = line.Substring(6, line.Length - 7);
                    if (int.TryParse(numStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx)
                        && idx >= 0 && idx < PresetSlotCount)
                    {
                        currentSlot = idx;
                    }
                    else
                    {
                        currentSlot = -1;
                    }
                    continue;
                }

                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string key = line.Substring(0, eq).Trim();
                string val = line.Substring(eq + 1).Trim();

                if (currentSlot < 0)
                {
                    if (key == "active_slot" && int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int act))
                        data.ActiveSlot = act;
                    continue;
                }

                OperatorProfile p = data.Slots[currentSlot];
                switch (key)
                {
                    case "preset_name": p.PresetName = Unescape(val); break;
                    case "callsign": p.Callsign = Unescape(val); break;
                    case "team": p.Team = ParseInt(val, p.Team); break;
                    case "role": p.RoleIndex = ParseInt(val, p.RoleIndex); break;
                    case "camo": p.CamoIndex = ParseInt(val, p.CamoIndex); break;
                    case "armor": p.ArmorTier = ParseInt(val, p.ArmorTier); break;
                    case "primary": p.PrimaryWeaponId = Unescape(val); break;
                    case "sidearm": p.SidearmWeaponId = Unescape(val); break;
                    case "finish": p.WeaponFinishIndex = ParseInt(val, p.WeaponFinishIndex); break;
                    case "optic": p.Optic = ParseInt(val, p.Optic); break;
                    case "muzzle": p.Muzzle = ParseInt(val, p.Muzzle); break;
                    case "laser": p.Laser = ParseInt(val, p.Laser); break;
                    case "flashlight": p.Flashlight = ParseInt(val, p.Flashlight); break;
                    case "grip": p.Grip = ParseInt(val, p.Grip); break;
                    case "mag_ammo": p.MagAmmo = ParseInt(val, p.MagAmmo); break;
                    case "barrel": p.Barrel = ParseInt(val, p.Barrel); break;
                    case "stock": p.Stock = ParseInt(val, p.Stock); break;
                    case "handguard": p.Handguard = ParseInt(val, p.Handguard); break;
                    case "accessory": p.Accessory = ParseInt(val, p.Accessory); break;
                    case "laser_on": p.LaserOn = val == "1" || string.Equals(val, "true", StringComparison.OrdinalIgnoreCase); break;
                    case "flashlight_on": p.FlashlightOn = val == "1" || string.Equals(val, "true", StringComparison.OrdinalIgnoreCase); break;
                    case "thermal_palette": p.ThermalPalette = ParseInt(val, p.ThermalPalette); break;
                    case "grenades": p.GrenadeCount = ParseInt(val, p.GrenadeCount); break;
                    case "nvg": p.HasNvg = val == "1" || string.Equals(val, "true", StringComparison.OrdinalIgnoreCase); break;
                    case "gp25": p.HasUnderbarrelGp25 = val == "1" || string.Equals(val, "true", StringComparison.OrdinalIgnoreCase); break;
                    case "shield": p.HasRiotShield = val == "1" || string.Equals(val, "true", StringComparison.OrdinalIgnoreCase); break;
                    case "fpv": p.HasFpvDrone = val == "1" || string.Equals(val, "true", StringComparison.OrdinalIgnoreCase); break;
                    case "atgm": p.HasAtgm = val == "1" || string.Equals(val, "true", StringComparison.OrdinalIgnoreCase); break;
                    case "auto_spawn": p.AutoSpawnOnBattleStart = val == "1" || string.Equals(val, "true", StringComparison.OrdinalIgnoreCase); break;
                    case "helmet_style": p.HelmetStyle = ParseInt(val, p.HelmetStyle); break;
                    case "helmet_color": p.HelmetColor = ParseInt(val, p.HelmetColor); break;
                    case "eyewear_style": p.EyewearStyle = ParseInt(val, p.EyewearStyle); break;
                    case "earpro_style": p.EarproStyle = ParseInt(val, p.EarproStyle); break;
                    case "face_style": p.FaceStyle = ParseInt(val, p.FaceStyle); break;
                    case "top_style": p.TopStyle = ParseInt(val, p.TopStyle); break;
                    case "patch_style": p.PatchStyle = ParseInt(val, p.PatchStyle); break;
                    case "vest_style": p.VestStyle = ParseInt(val, p.VestStyle); break;
                    case "vest_color": p.VestColor = ParseInt(val, p.VestColor); break;
                    case "vest_pouch": p.VestPouchPreset = ParseInt(val, p.VestPouchPreset); break;
                    case "chest_phone": p.HasChestPhone = val == "1" || string.Equals(val, "true", StringComparison.OrdinalIgnoreCase); break;
                    case "chest_radio": p.HasChestRadio = val == "1" || string.Equals(val, "true", StringComparison.OrdinalIgnoreCase); break;
                    case "ifak_pouch": p.HasIfakPouch = val == "1" || string.Equals(val, "true", StringComparison.OrdinalIgnoreCase); break;
                    case "backpack_style": p.BackpackStyle = ParseInt(val, p.BackpackStyle); break;
                    case "belt_style": p.BeltStyle = ParseInt(val, p.BeltStyle); break;
                    case "gloves_style": p.GlovesStyle = ParseInt(val, p.GlovesStyle); break;
                    case "gloves_color": p.GlovesColor = ParseInt(val, p.GlovesColor); break;
                    case "pants_style": p.PantsStyle = ParseInt(val, p.PantsStyle); break;
                    case "pants_color": p.PantsColor = ParseInt(val, p.PantsColor); break;
                    case "boots_style": p.BootsStyle = ParseInt(val, p.BootsStyle); break;
                }
            }

            data.EnsureSlots();
            return data;
        }

        public static OperatorStatDiff CompareStats(in OperatorStatSummary current, in OperatorStatSummary candidate)
        {
            return new OperatorStatDiff(
                candidate.Firepower - current.Firepower,
                candidate.RecoilControl - current.RecoilControl,
                candidate.Accuracy - current.Accuracy,
                candidate.Stealth - current.Stealth,
                candidate.Ergonomics - current.Ergonomics,
                candidate.VerticalRecoilControl - current.VerticalRecoilControl,
                candidate.HorizontalRecoilControl - current.HorizontalRecoilControl,
                candidate.WeaponStability - current.WeaponStability,
                candidate.AdsSpeed - current.AdsSpeed,
                candidate.EffectiveRangeM - current.EffectiveRangeM,
                candidate.MuzzleVelocityMs - current.MuzzleVelocityMs,
                candidate.TotalMassKg - current.TotalMassKg,
                candidate.ReferencePriceRub - current.ReferencePriceRub);
        }

        private static string Escape(string s)
        {
            return (s ?? "").Replace("\\", "\\\\").Replace("\n", " ").Replace("\r", "");
        }

        private static string Unescape(string s)
        {
            return (s ?? "").Replace("\\\\", "\\");
        }

        private static int ParseInt(string s, int fallback)
        {
            return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : fallback;
        }

        private static float ClampF(float v, float min, float max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }
    }
}
