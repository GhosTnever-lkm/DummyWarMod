using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DummyWarMod.Simulation
{
    /// <summary>
    /// Small JSON reader and writer for save files. Unity's JsonUtility silently drops lists and nested
    /// objects of plugin types in this game, so saves must not go through it.
    /// Objects are Dictionary&lt;string, object&gt;, arrays are List&lt;object&gt;, numbers are double.
    /// </summary>
    public static class SaveJson
    {
        private const int MaxDepth = 32;

        public static string Write(object value)
        {
            var sb = new StringBuilder(1024);
            WriteValue(sb, value, 0);
            sb.Append('\n');
            return sb.ToString();
        }

        /// <summary>Throws FormatException on damaged input, so callers can tell it from an empty save.</summary>
        public static object Read(string json) => Read(json, null, null);

        // Allow a schema to validate one unambiguous root numeric field before floating-point conversion.
        // All other fields (including nested fields of the same name) keep the ordinary reader.
        internal static object Read(string json, string exactRootNumberKey, Func<string, double> parseExactNumber)
        {
            if (json == null) throw new FormatException("JSON is null");
            int p = json.Length > 0 && json[0] == '\uFEFF' ? 1 : 0;
            object value = ReadValue(json, ref p, 0, exactRootNumberKey, parseExactNumber);
            SkipSpace(json, ref p);
            if (p != json.Length) throw Bad("unexpected text after the end", p);
            return value;
        }

        public static Dictionary<string, object> GetMap(Dictionary<string, object> map, string key)
            => map != null && map.TryGetValue(key, out object v) ? v as Dictionary<string, object> : null;

        public static List<object> GetList(Dictionary<string, object> map, string key)
            => map != null && map.TryGetValue(key, out object v) ? v as List<object> : null;

        public static string GetString(Dictionary<string, object> map, string key, string fallback)
            => map != null && map.TryGetValue(key, out object v) && v is string s ? s : fallback;

        public static bool GetBool(Dictionary<string, object> map, string key, bool fallback)
            => map != null && map.TryGetValue(key, out object v) && v is bool b ? b : fallback;

        public static float GetFloat(Dictionary<string, object> map, string key, float fallback)
            => map != null && map.TryGetValue(key, out object v) && v is double d && Math.Abs(d) <= float.MaxValue ? (float)d : fallback;

        public static int GetInt(Dictionary<string, object> map, string key, int fallback)
            => map != null && map.TryGetValue(key, out object v) && v is double d && d >= int.MinValue && d <= int.MaxValue ? (int)d : fallback;

        private static void WriteValue(StringBuilder sb, object value, int depth)
        {
            switch (value)
            {
                case null: sb.Append("null"); break;
                case string s: WriteString(sb, s); break;
                case bool b: sb.Append(b ? "true" : "false"); break;
                case int i: sb.Append(i.ToString(CultureInfo.InvariantCulture)); break;
                case float f: WriteNumber(sb, f, f.ToString("R", CultureInfo.InvariantCulture)); break;
                case double d: WriteNumber(sb, d, d.ToString("R", CultureInfo.InvariantCulture)); break;
                case Dictionary<string, object> map:
                {
                    if (map.Count == 0) { sb.Append("{}"); break; }
                    sb.Append('{');
                    bool first = true;
                    foreach (var kv in map)
                    {
                        if (!first) sb.Append(',');
                        first = false;
                        NewLine(sb, depth + 1);
                        WriteString(sb, kv.Key);
                        sb.Append(": ");
                        WriteValue(sb, kv.Value, depth + 1);
                    }
                    NewLine(sb, depth);
                    sb.Append('}');
                    break;
                }
                case List<object> list:
                {
                    if (list.Count == 0) { sb.Append("[]"); break; }
                    sb.Append('[');
                    for (int i = 0; i < list.Count; i++)
                    {
                        if (i > 0) sb.Append(',');
                        NewLine(sb, depth + 1);
                        WriteValue(sb, list[i], depth + 1);
                    }
                    NewLine(sb, depth);
                    sb.Append(']');
                    break;
                }
                default: throw new ArgumentException("SaveJson cannot write " + value.GetType().Name);
            }
        }

        private static void WriteNumber(StringBuilder sb, double value, string text)
            => sb.Append(double.IsNaN(value) || double.IsInfinity(value) ? "0" : text);

        private static void NewLine(StringBuilder sb, int depth) => sb.Append('\n').Append(' ', depth * 2);

        private static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\r') sb.Append("\\r");
                else if (c == '\t') sb.Append("\\t");
                else if (c < ' ') sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                else sb.Append(c);
            }
            sb.Append('"');
        }

        private static object ReadValue(string s, ref int p, int depth,
            string exactRootNumberKey = null, Func<string, double> parseExactNumber = null)
        {
            if (depth > MaxDepth) throw Bad("nested too deep", p);
            SkipSpace(s, ref p);
            if (p >= s.Length) throw Bad("unexpected end", p);
            char c = s[p];
            if (c == '{')
            {
                var map = new Dictionary<string, object>();
                p++;
                if (TryTake(s, ref p, '}')) return map;
                do
                {
                    SkipSpace(s, ref p);
                    string key = ReadString(s, ref p);
                    if (!TryTake(s, ref p, ':')) throw Bad("expected ':'", p);
                    if (parseExactNumber != null && key == exactRootNumberKey)
                    {
                        // ReadString has already decoded escapes, so equivalent spellings are duplicates too.
                        if (map.ContainsKey(key)) throw Bad("duplicate " + key, p);
                        SkipSpace(s, ref p);
                        map[key] = parseExactNumber(ReadNumberToken(s, ref p));
                    }
                    else map[key] = ReadValue(s, ref p, depth + 1);
                }
                while (TryTake(s, ref p, ','));
                if (!TryTake(s, ref p, '}')) throw Bad("expected '}'", p);
                return map;
            }
            if (c == '[')
            {
                var list = new List<object>();
                p++;
                if (TryTake(s, ref p, ']')) return list;
                do list.Add(ReadValue(s, ref p, depth + 1));
                while (TryTake(s, ref p, ','));
                if (!TryTake(s, ref p, ']')) throw Bad("expected ']'", p);
                return list;
            }
            if (c == '"') return ReadString(s, ref p);
            if (TryWord(s, ref p, "true")) return true;
            if (TryWord(s, ref p, "false")) return false;
            if (TryWord(s, ref p, "null")) return null;

            int start = p;
            string token = ReadNumberToken(s, ref p);
            if (p > start && double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double d)) return d;
            throw Bad("unexpected character", start);
        }

        private static string ReadNumberToken(string s, ref int p)
        {
            int start = p;
            while (p < s.Length && (char.IsDigit(s[p]) || "+-.eE".IndexOf(s[p]) >= 0)) p++;
            return s.Substring(start, p - start);
        }

        private static string ReadString(string s, ref int p)
        {
            if (p >= s.Length || s[p] != '"') throw Bad("expected a string", p);
            p++;
            var sb = new StringBuilder(32);
            while (p < s.Length)
            {
                char c = s[p++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                if (p >= s.Length) break;
                c = s[p++];
                switch (c)
                {
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u':
                        if (p + 4 > s.Length || !ushort.TryParse(s.Substring(p, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort code))
                            throw Bad("bad \\u escape", p);
                        sb.Append((char)code);
                        p += 4;
                        break;
                    default: sb.Append(c); break;
                }
            }
            throw Bad("unfinished string", p);
        }

        private static bool TryWord(string s, ref int p, string word)
        {
            if (string.CompareOrdinal(s, p, word, 0, word.Length) != 0) return false;
            p += word.Length;
            return true;
        }

        private static bool TryTake(string s, ref int p, char c)
        {
            SkipSpace(s, ref p);
            if (p >= s.Length || s[p] != c) return false;
            p++;
            return true;
        }

        private static void SkipSpace(string s, ref int p)
        {
            while (p < s.Length && char.IsWhiteSpace(s[p])) p++;
        }

        private static FormatException Bad(string what, int at) => new FormatException($"JSON: {what} at {at}");
    }
}
