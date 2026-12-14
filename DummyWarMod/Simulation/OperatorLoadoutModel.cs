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
        public bool LaserOn = true;
        public bool FlashlightOn = false;
        public int ThermalPalette = 0;       // WhiteHot

        // Tactical gear
        public int GrenadeCount = 3;         // 0..6
        public bool HasNvg = true;
        public bool HasUnderbarrelGp25 = false;
        public bool HasRiotShield = false;
        public bool HasFpvDrone = false;
        public bool HasAtgm = false;
        public bool AutoSpawnOnBattleStart = false;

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

            Optic = ClampInt(Optic, 0, 12);
            Muzzle = ClampInt(Muzzle, 0, 4);
            Laser = ClampInt(Laser, 0, 3);
            Flashlight = ClampInt(Flashlight, 0, 2);
            Grip = ClampInt(Grip, 0, 3);
            MagAmmo = ClampInt(MagAmmo, 0, 4);
            ThermalPalette = ClampInt(ThermalPalette, 0, 2);
            GrenadeCount = ClampInt(GrenadeCount, 0, 6);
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
        public readonly float RecoilControl;  // 0..100
        public readonly float Accuracy;       // 0..100
        public readonly float Stealth;        // 0..100
        public readonly float Ergonomics;     // 0..100

        public readonly float RecoilDelta;    // +/- points from attachments
        public readonly float AccuracyDelta;
        public readonly float StealthDelta;
        public readonly float ErgoDelta;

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
        {
            Firepower = firepower;
            RecoilControl = recoilControl;
            Accuracy = accuracy;
            Stealth = stealth;
            Ergonomics = ergonomics;
            RecoilDelta = recoilDelta;
            AccuracyDelta = accuracyDelta;
            StealthDelta = stealthDelta;
            ErgoDelta = ergoDelta;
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

        public OperatorStatDiff(float firepower, float recoil, float accuracy, float stealth, float ergo)
        {
            FirepowerDiff = firepower;
            RecoilDiff = recoil;
            AccuracyDiff = accuracy;
            StealthDiff = stealth;
            ErgoDiff = ergo;
        }

        public bool HasAnyChange =>
            Math.Abs(FirepowerDiff) >= 0.5f ||
            Math.Abs(RecoilDiff) >= 0.5f ||
            Math.Abs(AccuracyDiff) >= 0.5f ||
            Math.Abs(StealthDiff) >= 0.5f ||
            Math.Abs(ErgoDiff) >= 0.5f;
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

    public static class OperatorLoadoutModel
    {
        public const int PresetSlotCount = 5;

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
            "Олива Тактик"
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
                    Grip = 1,       // Vertical
                    MagAmmo = 1,    // Extended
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
                    Muzzle = 2,     // Heavy Suppressor
                    Laser = 2,      // Perst-4 Green
                    Flashlight = 0,
                    Grip = 2,       // Angled AFG
                    MagAmmo = 4,    // Subsonic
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
                    Laser = 1,
                    Flashlight = 1,
                    Grip = 3,       // Bipod
                    MagAmmo = 1,    // Extended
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
                    Muzzle = 1,     // SOCOM
                    Laser = 2,      // Perst-4
                    Flashlight = 2, // Flood
                    Grip = 1,
                    MagAmmo = 1,
                    LaserOn = true,
                    FlashlightOn = true,
                    GrenadeCount = 4,
                    HasNvg = true,
                    HasRiotShield = true
                }
            };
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
            float baseRecoilCtrl = ClampF(82f - baseRecoil * 28f, 15f, 92f);
            float baseAccuracy = ClampF(90f - baseDispersion * 16f, 18f, 95f);
            float baseStealth = baseSuppressed ? 82f : 26f;
            float baseErgo = ClampF(88f - baseMass * 7.5f, 18f, 94f);

            float recoilDelta = 0f;
            float accDelta = 0f;
            float stealthDelta = 0f;
            float ergoDelta = 0f;

            // Optic effects
            if (p.Optic >= 2 && p.Optic <= 5) { accDelta += 8f; ergoDelta += 4f; }
            else if (p.Optic >= 6 && p.Optic <= 8) { accDelta += 14f; ergoDelta -= 4f; }
            else if (p.Optic >= 9) { accDelta += 20f; ergoDelta -= 9f; }

            // Muzzle effects
            switch (p.Muzzle)
            {
                case 1: recoilDelta += 10f; stealthDelta += 42f; ergoDelta -= 4f; break;
                case 2: recoilDelta += 14f; stealthDelta += 56f; ergoDelta -= 8f; break;
                case 3: recoilDelta += 22f; accDelta += 5f; stealthDelta -= 10f; break;
                case 4: recoilDelta += 6f; stealthDelta += 12f; break;
            }

            // Laser & Flashlight
            if (p.Laser > 0) { accDelta += 7f; ergoDelta -= 2f; }
            if (p.Flashlight > 0) { ergoDelta -= 2f; }

            // Grip effects
            switch (p.Grip)
            {
                case 1: recoilDelta += 16f; ergoDelta += 3f; break;
                case 2: recoilDelta += 6f; ergoDelta += 12f; break;
                case 3: recoilDelta += 20f; accDelta += 10f; ergoDelta -= 7f; break;
            }

            // Mag/Ammo effects
            switch (p.MagAmmo)
            {
                case 1: ergoDelta -= 6f; break;
                case 4: stealthDelta += 18f; recoilDelta += 8f; break;
            }

            // Armor tier stats
            float maxHp = 130f;
            float speedMult = 1.0f;
            switch (p.ArmorTier)
            {
                case 0: maxHp = 105f; speedMult = 1.10f; ergoDelta += 6f; break;
                case 1: maxHp = 130f; speedMult = 1.00f; break;
                case 2: maxHp = 165f; speedMult = 0.93f; ergoDelta -= 5f; break;
                case 3: maxHp = 210f; speedMult = 0.86f; ergoDelta -= 10f; break;
            }

            return new OperatorStatSummary(
                ClampF(baseFirepower, 5f, 100f),
                ClampF(baseRecoilCtrl + recoilDelta, 5f, 100f),
                ClampF(baseAccuracy + accDelta, 5f, 100f),
                ClampF(baseStealth + stealthDelta, 5f, 100f),
                ClampF(baseErgo + ergoDelta, 5f, 100f),
                recoilDelta,
                accDelta,
                stealthDelta,
                ergoDelta,
                maxHp,
                speedMult);
        }

        /// <summary>
        /// Compact, dependency-free key=value INI-like serializer (immune to Unity JsonUtility stripping).
        /// </summary>
        public static string SerializeStore(OperatorPresetStoreData data)
        {
            if (data == null) data = new OperatorPresetStoreData();
            data.EnsureSlots();

            var sb = new StringBuilder(1024);
            sb.AppendLine("version=1");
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
                candidate.Ergonomics - current.Ergonomics);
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
