// Writes a script back as tidy JSON: top-level keys on their own lines, every cast / timeline / narration entry on one line
// (like the sample scripts), so editor writes stay readable in the Script tab and in diffs.
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace PolyApp
{
    public static class ScriptText
    {
        public static string Format(Dictionary<string, object> raw)
        {
            var sb = new StringBuilder("{");
            bool first = true;
            foreach (var kv in raw)
            {
                sb.Append(first ? "\n  " : ",\n  "); first = false;
                Str(sb, kv.Key); sb.Append(": ");
                if (kv.Value is List<object> l && l.Count > 0 && l[0] is Dictionary<string, object>)
                {
                    sb.Append('[');
                    for (int i = 0; i < l.Count; i++) { sb.Append(i == 0 ? "\n    " : ",\n    "); Compact(sb, l[i]); }
                    sb.Append("\n  ]");
                }
                else Compact(sb, kv.Value);
            }
            sb.Append("\n}\n");
            return sb.ToString();
        }

        static void Compact(StringBuilder sb, object o)
        {
            switch (o)
            {
                case null: sb.Append("null"); break;
                case string s: Str(sb, s); break;
                case bool b: sb.Append(b ? "true" : "false"); break;
                case double d: sb.Append(d.ToString("R", CultureInfo.InvariantCulture)); break;
                case float f: sb.Append(((double)f).ToString("R", CultureInfo.InvariantCulture)); break;
                case int n: sb.Append(n); break;
                case long n2: sb.Append(n2); break;
                case Dictionary<string, object> dict:
                    {
                        sb.Append("{ "); bool f1 = true;
                        foreach (var kv in dict) { if (!f1) sb.Append(", "); f1 = false; Str(sb, kv.Key); sb.Append(": "); Compact(sb, kv.Value); }
                        sb.Append(f1 ? "}" : " }"); break;
                    }
                case IEnumerable list:
                    {
                        sb.Append('['); bool f2 = true;
                        foreach (var v in list) { if (!f2) sb.Append(", "); f2 = false; Compact(sb, v); }
                        sb.Append(']'); break;
                    }
                default: Str(sb, o.ToString()); break;
            }
        }

        static void Str(StringBuilder sb, string s)
        {
            // same escaping as Json.Write
            sb.Append(Json.Write(s, false));
        }
    }

    /// <summary>Writes a character profile.json in the style the profiles already use (Python json indent=1): every level
    /// on its own lines with one space per level, except from the 4th level down (e.g. "stand"."poses"."pose4"), which is
    /// one compact line per entry. Used by the pose editor's "Save to pose".</summary>
    public static class ProfileText
    {
        public static string Format(Dictionary<string, object> root)
        {
            var sb = new StringBuilder();
            Write(sb, root, 0);
            sb.Append('\n');
            return sb.ToString();
        }

        static void Write(StringBuilder sb, object o, int depth)
        {
            bool container = o is Dictionary<string, object> || (o is IList && !(o is string));
            if (!container || depth >= 3) { Compact(sb, o); return; }
            string ind = new string(' ', depth + 1), end = new string(' ', depth);
            if (o is Dictionary<string, object> d)
            {
                if (d.Count == 0) { sb.Append("{}"); return; }
                sb.Append("{\n"); int i = 0;
                foreach (var kv in d)
                {
                    sb.Append(ind); sb.Append(Json.Write(kv.Key, false)); sb.Append(": ");
                    Write(sb, kv.Value, depth + 1);
                    sb.Append(++i < d.Count ? ",\n" : "\n");
                }
                sb.Append(end); sb.Append('}');
            }
            else
            {
                var l = (IList)o;
                if (l.Count == 0) { sb.Append("[]"); return; }
                sb.Append("[\n");
                for (int i = 0; i < l.Count; i++) { sb.Append(ind); Write(sb, l[i], depth + 1); sb.Append(i + 1 < l.Count ? ",\n" : "\n"); }
                sb.Append(end); sb.Append(']');
            }
        }

        static void Compact(StringBuilder sb, object o)
        {
            switch (o)
            {
                case null: sb.Append("null"); break;
                case string s: sb.Append(Json.Write(s, false)); break;
                case bool b: sb.Append(b ? "true" : "false"); break;
                case double v: sb.Append(v.ToString("R", CultureInfo.InvariantCulture)); break;
                case float f: sb.Append(((double)f).ToString("R", CultureInfo.InvariantCulture)); break;
                case int n: sb.Append(n); break;
                case long n2: sb.Append(n2); break;
                case Dictionary<string, object> dict:
                    {
                        sb.Append('{'); bool f1 = true;
                        foreach (var kv in dict) { if (!f1) sb.Append(", "); f1 = false; sb.Append(Json.Write(kv.Key, false)); sb.Append(": "); Compact(sb, kv.Value); }
                        sb.Append('}'); break;
                    }
                case IEnumerable list:
                    {
                        sb.Append('['); bool f2 = true;
                        foreach (var v in list) { if (!f2) sb.Append(", "); f2 = false; Compact(sb, v); }
                        sb.Append(']'); break;
                    }
                default: sb.Append(Json.Write(o.ToString(), false)); break;
            }
        }
    }
}
