using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DummyWarMod.Simulation
{
    public enum QuickBattleMapId
    {
        CombatZone = 0,
        DeadGround = 1,
        EasternBattle = 2,
        CqbRoom = 3,
        TrenchRedoubt = 4,
        AssaultHouse = 5,
        HighwayCheckpoint = 6,
        UrbanCrossroads = 7,
        WarehouseDepot = 8,
        Labyrinth = 9
    }

    public struct QuickBattleConfig
    {
        public string PresetName;
        public QuickBattleMapId Map;
        public int LightingMode;            // 0 = Day, 1 = Dusk, 2 = Night
        public int WeatherMode;             // 0 = Clear, 1 = Overcast, 2 = Rain, 3 = HeavyFog
        public int AlphaCount;              // 2 .. 50
        public int BravoCount;              // 2 .. 50
        public bool EnableCivilians;
        public int CivilianCount;           // 0 .. 18
        public bool EnableVehicles;
        public bool EnableFpvDrones;
        public bool EnableSurrenderPerfidy;
        public bool EnableDeepAnatomy;
        public bool JoinAsPlayer;

        public void Sanitize()
        {
            if (string.IsNullOrWhiteSpace(PresetName)) PresetName = "Свой сценарий";
            PresetName = PresetName.Trim();
            if (PresetName.Length > 36) PresetName = PresetName.Substring(0, 36);
            int mapInt = (int)Map;
            if (mapInt < 0 || mapInt > (int)QuickBattleMapId.Labyrinth) Map = QuickBattleMapId.CqbRoom;
            LightingMode = SimMath.Clamp(LightingMode, 0, 2);
            WeatherMode = SimMath.Clamp(WeatherMode, 0, 3);
            AlphaCount = SimMath.Clamp(AlphaCount, 2, 50);
            BravoCount = SimMath.Clamp(BravoCount, 2, 50);
            CivilianCount = SimMath.Clamp(CivilianCount, 0, 18);
            if (!EnableCivilians) CivilianCount = Math.Max(0, CivilianCount);
            else if (CivilianCount == 0) CivilianCount = 6;
        }
    }

    /// <summary>
    /// Pure simulation data model, curated presets, validation, and zero-dependency JSON persistence
    /// for the Quick Battle Constructor menu.
    /// </summary>
    public static class QuickBattleCatalog
    {
        public const int MaxUserPresets = 8;

        public static readonly QuickBattleMapId[] AllMaps =
        {
            QuickBattleMapId.CqbRoom,
            QuickBattleMapId.AssaultHouse,
            QuickBattleMapId.TrenchRedoubt,
            QuickBattleMapId.HighwayCheckpoint,
            QuickBattleMapId.UrbanCrossroads,
            QuickBattleMapId.WarehouseDepot,
            QuickBattleMapId.Labyrinth,
            QuickBattleMapId.CombatZone,
            QuickBattleMapId.DeadGround,
            QuickBattleMapId.EasternBattle
        };

        public static readonly QuickBattleConfig[] BuiltInPresets =
        {
            new QuickBattleConfig
            {
                PresetName = "CQB Штурм 8v8",
                Map = QuickBattleMapId.CqbRoom,
                LightingMode = 0,
                WeatherMode = 0,
                AlphaCount = 8,
                BravoCount = 8,
                EnableCivilians = true,
                CivilianCount = 4,
                EnableVehicles = false,
                EnableFpvDrones = false,
                EnableSurrenderPerfidy = true,
                EnableDeepAnatomy = true,
                JoinAsPlayer = true
            },
            new QuickBattleConfig
            {
                PresetName = "Ночной рейд · Блокпост",
                Map = QuickBattleMapId.HighwayCheckpoint,
                LightingMode = 2,
                WeatherMode = 2,
                AlphaCount = 10,
                BravoCount = 10,
                EnableCivilians = true,
                CivilianCount = 4,
                EnableVehicles = true,
                EnableFpvDrones = true,
                EnableSurrenderPerfidy = true,
                EnableDeepAnatomy = true,
                JoinAsPlayer = true
            },
            new QuickBattleConfig
            {
                PresetName = "Окопный бой 12v12",
                Map = QuickBattleMapId.TrenchRedoubt,
                LightingMode = 1,
                WeatherMode = 1,
                AlphaCount = 12,
                BravoCount = 12,
                EnableCivilians = false,
                CivilianCount = 0,
                EnableVehicles = false,
                EnableFpvDrones = true,
                EnableSurrenderPerfidy = true,
                EnableDeepAnatomy = true,
                JoinAsPlayer = true
            },
            new QuickBattleConfig
            {
                PresetName = "Сражение 25v25 · Город",
                Map = QuickBattleMapId.CombatZone,
                LightingMode = 0,
                WeatherMode = 0,
                AlphaCount = 25,
                BravoCount = 25,
                EnableCivilians = true,
                CivilianCount = 8,
                EnableVehicles = true,
                EnableFpvDrones = true,
                EnableSurrenderPerfidy = true,
                EnableDeepAnatomy = true,
                JoinAsPlayer = false
            }
        };

        public static QuickBattleConfig CreateDefault()
        {
            QuickBattleConfig cfg = BuiltInPresets[0];
            cfg.Sanitize();
            return cfg;
        }

        public static bool IsCustomArena(QuickBattleMapId map)
        {
            return map >= QuickBattleMapId.CqbRoom;
        }

        public static string GetVanillaSceneName(QuickBattleMapId map)
        {
            switch (map)
            {
                case QuickBattleMapId.DeadGround: return "DeadGround";
                case QuickBattleMapId.EasternBattle: return "EasternBattle";
                default: return "CombatZone";
            }
        }

        public static string MapNameRu(QuickBattleMapId map)
        {
            switch (map)
            {
                case QuickBattleMapId.CombatZone: return "Городская зона";
                case QuickBattleMapId.DeadGround: return "Мёртвая земля";
                case QuickBattleMapId.EasternBattle: return "Восточный рубеж";
                case QuickBattleMapId.CqbRoom: return "Комната CQB";
                case QuickBattleMapId.TrenchRedoubt: return "Окопный редут";
                case QuickBattleMapId.AssaultHouse: return "2-эт. особняк";
                case QuickBattleMapId.HighwayCheckpoint: return "Блокпост на шоссе";
                case QuickBattleMapId.UrbanCrossroads: return "Город. перекрёсток";
                case QuickBattleMapId.WarehouseDepot: return "Склад / Промзона";
                case QuickBattleMapId.Labyrinth: return "Лабиринт";
                default: return "Комната CQB";
            }
        }

        public static string MapTagRu(QuickBattleMapId map)
        {
            switch (map)
            {
                case QuickBattleMapId.CqbRoom: return "CQB · 44×32м";
                case QuickBattleMapId.AssaultHouse: return "ДОМ · 2 ЭТАЖА";
                case QuickBattleMapId.TrenchRedoubt: return "ОКОПЫ · 56×36м";
                case QuickBattleMapId.HighwayCheckpoint: return "ШОССЕ · 64×36м";
                case QuickBattleMapId.UrbanCrossroads: return "КВАРТАЛ · 62×44м";
                case QuickBattleMapId.WarehouseDepot: return "АНГАР · 58×40м";
                case QuickBattleMapId.Labyrinth: return "НОВЫЙ КАЖДЫЙ РАЗ";
                case QuickBattleMapId.CombatZone: return "ОТКРЫТАЯ · ГОРОД";
                case QuickBattleMapId.DeadGround: return "ОТКРЫТАЯ · ПОЛЕ";
                case QuickBattleMapId.EasternBattle: return "ОТКРЫТАЯ · РУБЕЖ";
                default: return "АРЕНА";
            }
        }

        public static string LightingNameRu(int mode)
        {
            switch (SimMath.Clamp(mode, 0, 2))
            {
                case 1: return "Сумерки";
                case 2: return "Ночь";
                default: return "День";
            }
        }

        public static string WeatherNameRu(int mode)
        {
            switch (SimMath.Clamp(mode, 0, 3))
            {
                case 1: return "Пасмурно";
                case 2: return "Дождь";
                case 3: return "Туман";
                default: return "Ясно";
            }
        }

        public static string BuildSummaryRu(in QuickBattleConfig cfg)
        {
            string extras = "";
            if (cfg.EnableCivilians && cfg.CivilianCount > 0) extras += $"Мирные ({cfg.CivilianCount})";
            if (cfg.EnableVehicles) extras += (extras.Length > 0 ? " · " : "") + "Техника";
            if (cfg.EnableFpvDrones) extras += (extras.Length > 0 ? " · " : "") + "FPV";
            if (extras.Length == 0) extras = "Чистая пехота";

            string role = cfg.JoinAsPlayer ? "Вступить в бой" : "Наблюдатель";
            return $"{MapNameRu(cfg.Map)} · {LightingNameRu(cfg.LightingMode)} / {WeatherNameRu(cfg.WeatherMode)}\n"
                + $"Силы: Альфа {cfg.AlphaCount} vs Браво {cfg.BravoCount} · {extras} · {role}";
        }

        public static string SerializePresetsJson(IList<QuickBattleConfig> presets)
        {
            var sb = new StringBuilder(1024);
            sb.Append("[\n");
            if (presets != null)
            {
                int count = Math.Min(presets.Count, MaxUserPresets);
                for (int i = 0; i < count; i++)
                {
                    QuickBattleConfig p = presets[i];
                    p.Sanitize();
                    sb.Append("  {");
                    sb.Append("\"name\":\"").Append(EscapeJson(p.PresetName)).Append("\",");
                    sb.Append("\"map\":").Append((int)p.Map).Append(',');
                    sb.Append("\"lighting\":").Append(p.LightingMode).Append(',');
                    sb.Append("\"weather\":").Append(p.WeatherMode).Append(',');
                    sb.Append("\"alpha\":").Append(p.AlphaCount).Append(',');
                    sb.Append("\"bravo\":").Append(p.BravoCount).Append(',');
                    sb.Append("\"civ\":").Append(p.EnableCivilians ? "true" : "false").Append(',');
                    sb.Append("\"civCount\":").Append(p.CivilianCount).Append(',');
                    sb.Append("\"veh\":").Append(p.EnableVehicles ? "true" : "false").Append(',');
                    sb.Append("\"fpv\":").Append(p.EnableFpvDrones ? "true" : "false").Append(',');
                    sb.Append("\"pow\":").Append(p.EnableSurrenderPerfidy ? "true" : "false").Append(',');
                    sb.Append("\"anat\":").Append(p.EnableDeepAnatomy ? "true" : "false").Append(',');
                    sb.Append("\"join\":").Append(p.JoinAsPlayer ? "true" : "false");
                    sb.Append('}');
                    if (i + 1 < count) sb.Append(',');
                    sb.Append('\n');
                }
            }
            sb.Append("]\n");
            return sb.ToString();
        }

        public static List<QuickBattleConfig> DeserializePresetsJson(string json)
        {
            var result = new List<QuickBattleConfig>(MaxUserPresets);
            if (string.IsNullOrWhiteSpace(json)) return result;

            int pos = 0;
            while (pos < json.Length && result.Count < MaxUserPresets)
            {
                int objStart = json.IndexOf('{', pos);
                if (objStart < 0) break;
                int objEnd = FindMatchingBrace(json, objStart);
                if (objEnd < 0) break;

                string block = json.Substring(objStart + 1, objEnd - objStart - 1);
                QuickBattleConfig cfg = CreateDefault();
                cfg.PresetName = ExtractString(block, "name", "Свой сценарий");
                cfg.Map = (QuickBattleMapId)ExtractInt(block, "map", (int)QuickBattleMapId.CqbRoom);
                cfg.LightingMode = ExtractInt(block, "lighting", 0);
                cfg.WeatherMode = ExtractInt(block, "weather", 0);
                cfg.AlphaCount = ExtractInt(block, "alpha", 8);
                cfg.BravoCount = ExtractInt(block, "bravo", 8);
                cfg.EnableCivilians = ExtractBool(block, "civ", false);
                cfg.CivilianCount = ExtractInt(block, "civCount", 4);
                cfg.EnableVehicles = ExtractBool(block, "veh", false);
                cfg.EnableFpvDrones = ExtractBool(block, "fpv", false);
                cfg.EnableSurrenderPerfidy = ExtractBool(block, "pow", true);
                cfg.EnableDeepAnatomy = ExtractBool(block, "anat", true);
                cfg.JoinAsPlayer = ExtractBool(block, "join", true);
                cfg.Sanitize();
                result.Add(cfg);

                pos = objEnd + 1;
            }
            return result;
        }

        private static int FindMatchingBrace(string s, int openIdx)
        {
            bool inStr = false;
            bool esc = false;
            int depth = 0;
            for (int i = openIdx; i < s.Length; i++)
            {
                char c = s[i];
                if (inStr)
                {
                    if (esc) esc = false;
                    else if (c == '\\') esc = true;
                    else if (c == '"') inStr = false;
                    continue;
                }
                if (c == '"') inStr = true;
                else if (c == '{') depth++;
                else if (c == '}')
                {
                    depth--;
                    if (depth == 0) return i;
                }
            }
            return -1;
        }

        private static string EscapeJson(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var sb = new StringBuilder(text.Length + 8);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '\\') sb.Append("\\\\");
                else if (c == '"') sb.Append("\\\"");
                else if (c == '\n' || c == '\r' || c == '\t') sb.Append(' ');
                else sb.Append(c);
            }
            return sb.ToString();
        }

        private static int FindKeyValueStart(string block, string key)
        {
            string token = "\"" + key + "\"";
            int idx = block.IndexOf(token, StringComparison.Ordinal);
            if (idx < 0) return -1;
            int colon = block.IndexOf(':', idx + token.Length);
            if (colon < 0) return -1;
            int p = colon + 1;
            while (p < block.Length && char.IsWhiteSpace(block[p])) p++;
            return p < block.Length ? p : -1;
        }

        private static string ExtractString(string block, string key, string fallback)
        {
            int p = FindKeyValueStart(block, key);
            if (p < 0 || block[p] != '"') return fallback;
            p++;
            var sb = new StringBuilder(32);
            bool esc = false;
            while (p < block.Length)
            {
                char c = block[p++];
                if (esc) { sb.Append(c); esc = false; continue; }
                if (c == '\\') { esc = true; continue; }
                if (c == '"') break;
                sb.Append(c);
            }
            return sb.Length > 0 ? sb.ToString() : fallback;
        }

        private static int ExtractInt(string block, string key, int fallback)
        {
            int p = FindKeyValueStart(block, key);
            if (p < 0) return fallback;
            int end = p;
            if (end < block.Length && (block[end] == '-' || block[end] == '+')) end++;
            while (end < block.Length && char.IsDigit(block[end])) end++;
            if (end <= p) return fallback;
            return int.TryParse(block.Substring(p, end - p), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)
                ? v : fallback;
        }

        private static bool ExtractBool(string block, string key, bool fallback)
        {
            int p = FindKeyValueStart(block, key);
            if (p < 0) return fallback;
            if (p + 4 <= block.Length && string.Compare(block, p, "true", 0, 4, StringComparison.OrdinalIgnoreCase) == 0) return true;
            if (p + 5 <= block.Length && string.Compare(block, p, "false", 0, 5, StringComparison.OrdinalIgnoreCase) == 0) return false;
            return fallback;
        }
    }
}
