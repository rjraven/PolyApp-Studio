// Tiny JSON reader/writer (no package needed). Objects -> Dictionary<string, object>, arrays -> List<object>,
// numbers -> double, strings, bools, null.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace PolyAppLogger
{
    internal static class LJson
    {
        public static object Parse(string s)
        {
            if (s == null) return null;
            int i = 0;
            var v = ParseValue(s, ref i);
            return v;
        }

        static void Ws(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }

        static object ParseValue(string s, ref int i)
        {
            Ws(s, ref i);
            if (i >= s.Length) throw new FormatException("Unexpected end of JSON");
            char c = s[i];
            if (c == '{') return ParseObject(s, ref i);
            if (c == '[') return ParseArray(s, ref i);
            if (c == '"') return ParseString(s, ref i);
            if (c == 't' && string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
            if (c == 'f' && string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
            if (c == 'n' && string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return null; }
            return ParseNumber(s, ref i);
        }

        static Dictionary<string, object> ParseObject(string s, ref int i)
        {
            var d = new Dictionary<string, object>();
            i++; Ws(s, ref i);
            if (s[i] == '}') { i++; return d; }
            while (true)
            {
                Ws(s, ref i);
                string k = ParseString(s, ref i);
                Ws(s, ref i);
                if (s[i] != ':') throw new FormatException("Expected ':' at " + i);
                i++;
                d[k] = ParseValue(s, ref i);
                Ws(s, ref i);
                if (s[i] == ',') { i++; continue; }
                if (s[i] == '}') { i++; return d; }
                throw new FormatException("Expected ',' or '}' at " + i);
            }
        }

        static List<object> ParseArray(string s, ref int i)
        {
            var l = new List<object>();
            i++; Ws(s, ref i);
            if (s[i] == ']') { i++; return l; }
            while (true)
            {
                l.Add(ParseValue(s, ref i));
                Ws(s, ref i);
                if (s[i] == ',') { i++; continue; }
                if (s[i] == ']') { i++; return l; }
                throw new FormatException("Expected ',' or ']' at " + i);
            }
        }

        static string ParseString(string s, ref int i)
        {
            if (s[i] != '"') throw new FormatException("Expected string at " + i);
            i++;
            var sb = new StringBuilder();
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c == '\\')
                {
                    char e = s[i++];
                    switch (e)
                    {
                        case 'n': sb.Append('\n'); break;
                        case 't': sb.Append('\t'); break;
                        case 'r': sb.Append('\r'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'u': sb.Append((char)Convert.ToInt32(s.Substring(i, 4), 16)); i += 4; break;
                        default: sb.Append(e); break;
                    }
                }
                else sb.Append(c);
            }
            throw new FormatException("Unterminated string");
        }

        static object ParseNumber(string s, ref int i)
        {
            int st = i;
            while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            if (st == i) throw new FormatException("Unexpected character '" + s[i] + "' at " + i);
            return double.Parse(s.Substring(st, i - st), NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        // ---------- writer ----------
        public static string Write(object o, bool pretty = true)
        {
            var sb = new StringBuilder();
            WriteValue(sb, o, pretty, 0);
            return sb.ToString();
        }

        static void Indent(StringBuilder sb, bool pretty, int n) { if (pretty) { sb.Append('\n'); sb.Append(' ', n * 2); } }

        static void WriteValue(StringBuilder sb, object o, bool pretty, int depth)
        {
            switch (o)
            {
                case null: sb.Append("null"); break;
                case string str: WriteString(sb, str); break;
                case bool b: sb.Append(b ? "true" : "false"); break;
                case double d: sb.Append(d.ToString("R", CultureInfo.InvariantCulture)); break;
                case float f: sb.Append(((double)f).ToString("R", CultureInfo.InvariantCulture)); break;
                case int n: sb.Append(n); break;
                case long n2: sb.Append(n2); break;
                case Dictionary<string, object> d2:
                    sb.Append('{'); bool first = true;
                    foreach (var kv in d2)
                    {
                        if (!first) sb.Append(','); first = false;
                        Indent(sb, pretty, depth + 1); WriteString(sb, kv.Key); sb.Append(pretty ? ": " : ":");
                        WriteValue(sb, kv.Value, pretty, depth + 1);
                    }
                    if (!first) Indent(sb, pretty, depth);
                    sb.Append('}'); break;
                case System.Collections.IEnumerable list:
                    sb.Append('['); bool f2 = true;
                    foreach (var v in list) { if (!f2) sb.Append(pretty ? ", " : ","); f2 = false; WriteValue(sb, v, pretty, depth + 1); }
                    sb.Append(']'); break;
                default: WriteString(sb, o.ToString()); break;
            }
        }

        static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 32) sb.Append("\\u").Append(((int)c).ToString("x4")); else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }
    }

    /// <summary>Convenience readers for parsed JSON objects.</summary>
    internal static class LJsonExt
    {
        public static object Get(this Dictionary<string, object> d, string k) => d != null && d.TryGetValue(k, out var v) ? v : null;
        public static bool Has(this Dictionary<string, object> d, string k) => d != null && d.ContainsKey(k) && d[k] != null;

        public static float F(this Dictionary<string, object> d, string k, float def = 0f)
        {
            var v = d.Get(k);
            if (v is double x) return (float)x;
            if (v is bool b) return b ? 1 : 0;
            if (v is string s && float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var p)) return p;
            return def;
        }
        public static int I(this Dictionary<string, object> d, string k, int def = 0) => d.Get(k) is double x ? (int)Math.Round(x) : def;
        public static string S(this Dictionary<string, object> d, string k, string def = null)
        {
            var v = d.Get(k);
            if (v == null) return def;
            if (v is string s) return s;
            if (v is double x) return x.ToString(CultureInfo.InvariantCulture);
            if (v is bool b) return b ? "true" : "false";
            return def;
        }
        public static bool B(this Dictionary<string, object> d, string k, bool def = false)
        {
            var v = d.Get(k);
            if (v is bool b) return b;
            if (v is double x) return x != 0;
            if (v is string s) return s == "true";
            return def;
        }
        public static Dictionary<string, object> O(this Dictionary<string, object> d, string k) => d.Get(k) as Dictionary<string, object>;
        public static List<object> L(this Dictionary<string, object> d, string k) => d.Get(k) as List<object>;

        /// <summary>[x, z] -> (x, 0, z); [x, y, z] -> (x, y, z). Null if not an array of numbers.</summary>
        public static Vector3? Vec(object v)
        {
            if (v is List<object> l && l.Count >= 2 && l[0] is double a && l[1] is double b)
            {
                if (l.Count >= 3 && l[2] is double c) return new Vector3((float)a, (float)b, (float)c);
                return new Vector3((float)a, 0, (float)b);
            }
            return null;
        }
        public static float[] Floats(object v)
        {
            if (!(v is List<object> l)) return null;
            var r = new float[l.Count];
            for (int i = 0; i < l.Count; i++) r[i] = l[i] is double x ? (float)x : 0f;
            return r;
        }
    }
}
