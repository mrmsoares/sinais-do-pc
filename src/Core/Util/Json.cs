using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace SinaisDoPC.Core
{
    /// <summary>
    /// JSON mínimo (o .NET Framework não traz System.Text.Json). Objetos viram
    /// Dictionary&lt;string, object&gt;, listas viram List&lt;object&gt;, números viram double.
    /// </summary>
    public static class Json
    {
        public static object Parse(string s)
        {
            int i = 0;
            var v = ParseValue(s, ref i);
            SkipWs(s, ref i);
            if (i != s.Length) throw new FormatException("JSON com conteúdo após o fim, posição " + i);
            return v;
        }

        public static Dictionary<string, object> ParseObject(string s) => Parse(s) as Dictionary<string, object> ?? throw new FormatException("JSON não é um objeto");

        static void SkipWs(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }

        static object ParseValue(string s, ref int i)
        {
            SkipWs(s, ref i);
            if (i >= s.Length) throw new FormatException("JSON incompleto");
            char c = s[i];
            if (c == '{')
            {
                var d = new Dictionary<string, object>(StringComparer.Ordinal);
                i++; SkipWs(s, ref i);
                if (s[i] == '}') { i++; return d; }
                while (true)
                {
                    SkipWs(s, ref i);
                    string k = ParseString(s, ref i);
                    SkipWs(s, ref i);
                    if (s[i] != ':') throw new FormatException("Esperado ':' na posição " + i);
                    i++;
                    d[k] = ParseValue(s, ref i);
                    SkipWs(s, ref i);
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] == '}') { i++; return d; }
                    throw new FormatException("Esperado ',' ou '}' na posição " + i);
                }
            }
            if (c == '[')
            {
                var l = new List<object>();
                i++; SkipWs(s, ref i);
                if (s[i] == ']') { i++; return l; }
                while (true)
                {
                    l.Add(ParseValue(s, ref i));
                    SkipWs(s, ref i);
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] == ']') { i++; return l; }
                    throw new FormatException("Esperado ',' ou ']' na posição " + i);
                }
            }
            if (c == '"') return ParseString(s, ref i);
            if (s.Length - i >= 4 && string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
            if (s.Length - i >= 5 && string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
            if (s.Length - i >= 4 && string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return null; }
            int start = i;
            while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            if (start == i) throw new FormatException("Valor JSON inválido na posição " + i);
            return double.Parse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        static string ParseString(string s, ref int i)
        {
            if (s[i] != '"') throw new FormatException("Esperado '\"' na posição " + i);
            i++;
            var sb = new StringBuilder();
            while (true)
            {
                char c = s[i++];
                if (c == '"') break;
                if (c == '\\')
                {
                    char e = s[i++];
                    switch (e)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u': sb.Append((char)Convert.ToInt32(s.Substring(i, 4), 16)); i += 4; break;
                        default: throw new FormatException("Escape inválido");
                    }
                }
                else sb.Append(c);
            }
            return sb.ToString();
        }

        public static string Serialize(object o, bool indent = false)
        {
            var sb = new StringBuilder();
            Write(sb, o, indent, 0);
            return sb.ToString();
        }

        static void Write(StringBuilder sb, object o, bool indent, int level)
        {
            switch (o)
            {
                case null: sb.Append("null"); return;
                case string s: WriteString(sb, s); return;
                case bool b: sb.Append(b ? "true" : "false"); return;
                case DateTime dt: WriteString(sb, dt.ToString("o", CultureInfo.InvariantCulture)); return;
                case double d: sb.Append(double.IsNaN(d) || double.IsInfinity(d) ? "null" : d.ToString("R", CultureInfo.InvariantCulture)); return;
                case float f: sb.Append(f.ToString("R", CultureInfo.InvariantCulture)); return;
                case int or long or uint or ulong or short or ushort or byte or decimal:
                    sb.Append(Convert.ToString(o, CultureInfo.InvariantCulture)); return;
                case Enum en: WriteString(sb, en.ToString()); return;
                case IDictionary dict:
                    {
                        sb.Append('{');
                        bool first = true;
                        foreach (DictionaryEntry kv in dict)
                        {
                            if (!first) sb.Append(',');
                            first = false;
                            if (indent) { sb.Append('\n').Append(' ', (level + 1) * 2); }
                            WriteString(sb, Convert.ToString(kv.Key, CultureInfo.InvariantCulture));
                            sb.Append(indent ? ": " : ":");
                            Write(sb, kv.Value, indent, level + 1);
                        }
                        if (indent && !first) { sb.Append('\n').Append(' ', level * 2); }
                        sb.Append('}');
                        return;
                    }
                case IEnumerable list:
                    {
                        sb.Append('[');
                        bool first = true;
                        foreach (var x in list)
                        {
                            if (!first) sb.Append(',');
                            first = false;
                            if (indent) { sb.Append('\n').Append(' ', (level + 1) * 2); }
                            Write(sb, x, indent, level + 1);
                        }
                        if (indent && !first) { sb.Append('\n').Append(' ', level * 2); }
                        sb.Append(']');
                        return;
                    }
                default: WriteString(sb, o.ToString()); return;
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
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        // Acesso tolerante a campos.
        public static string Str(this Dictionary<string, object> d, string k, string def = null) { object v; return d != null && d.TryGetValue(k, out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : def; }
        public static double Num(this Dictionary<string, object> d, string k, double def = 0)
        {
            object v = null;
            if (d == null || !d.TryGetValue(k, out v) || v == null) return def;
            if (v is double x) return x;
            if (v is string sv && double.TryParse(sv, NumberStyles.Float, CultureInfo.InvariantCulture, out var y)) return y;
            return def;
        }
        /// <summary>Inteiro de 64 bits exato (gravado como texto para não perder precisão em double).</summary>
        public static long Long(this Dictionary<string, object> d, string k, long def = 0)
        {
            object v = null;
            if (d == null || !d.TryGetValue(k, out v) || v == null) return def;
            if (v is string s && long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l)) return l;
            if (v is double x) return (long)x;
            return def;
        }
        public static bool Bool(this Dictionary<string, object> d, string k, bool def = false) { object v; return d != null && d.TryGetValue(k, out v) && v is bool b ? b : def; }
        public static Dictionary<string, object> Obj(this Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) ? v as Dictionary<string, object> : null; }
        public static List<object> Arr(this Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) ? v as List<object> : null; }
    }
}
