using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Roomfire.Core
{
    /// <summary>
    /// A small JSON reader for tool-written files that JsonUtility cannot read (objects keyed by name,
    /// such as Art/Hands/HandPoses.json). Objects become Dictionary&lt;string, object&gt; (key order kept
    /// in <see cref="Keys"/>), arrays List&lt;object&gt;, numbers double, plus string, bool and null.
    /// Editor and setup time only: it allocates freely.
    /// </summary>
    public static class JsonLite
    {
        /// <summary>Parses <paramref name="text"/>; throws FormatException with the offset on bad input.</summary>
        public static object Parse(string text)
        {
            int i = 0;
            object v = Value(text, ref i);
            Skip(text, ref i);
            if (i != text.Length) throw Error(i, "trailing characters");
            return v;
        }

        /// <summary>The key order of an object Parse returned (Dictionary order is not guaranteed).</summary>
        public static List<string> Keys(object obj)
        {
            return obj is Obj o ? o.Order : new List<string>();
        }

        public static Dictionary<string, object> AsObject(object v) => v as Dictionary<string, object>;
        public static List<object> AsArray(object v) => v as List<object>;

        /// <summary>The member <paramref name="key"/> of an object, or null.</summary>
        public static object Get(object obj, string key)
        {
            return obj is Dictionary<string, object> d && d.TryGetValue(key, out var v) ? v : null;
        }

        /// <summary>A number array as floats, or null when <paramref name="v"/> is not an array of numbers.</summary>
        public static float[] Floats(object v)
        {
            if (!(v is List<object> list)) return null;
            var f = new float[list.Count];
            for (int k = 0; k < list.Count; k++)
            {
                if (!(list[k] is double d)) return null;
                f[k] = (float)d;
            }
            return f;
        }

        private sealed class Obj : Dictionary<string, object>
        {
            public readonly List<string> Order = new List<string>();
        }

        private static FormatException Error(int at, string what) => new FormatException("JSON: " + what + " at offset " + at);

        private static void Skip(string s, ref int i)
        {
            while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\n' || s[i] == '\r')) i++;
        }

        private static object Value(string s, ref int i)
        {
            Skip(s, ref i);
            if (i >= s.Length) throw Error(i, "unexpected end");
            char c = s[i];
            if (c == '{') return ReadObject(s, ref i);
            if (c == '[') return ReadArray(s, ref i);
            if (c == '"') return ReadString(s, ref i);
            if (Word(s, ref i, "true")) return true;
            if (Word(s, ref i, "false")) return false;
            if (Word(s, ref i, "null")) return null;
            return ReadNumber(s, ref i);
        }

        private static bool Word(string s, ref int i, string w)
        {
            if (string.CompareOrdinal(s, i, w, 0, w.Length) != 0) return false;
            i += w.Length;
            return true;
        }

        private static Obj ReadObject(string s, ref int i)
        {
            var o = new Obj();
            i++;
            Skip(s, ref i);
            if (i < s.Length && s[i] == '}') { i++; return o; }
            while (true)
            {
                Skip(s, ref i);
                if (i >= s.Length || s[i] != '"') throw Error(i, "expected a key");
                string key = ReadString(s, ref i);
                Skip(s, ref i);
                if (i >= s.Length || s[i] != ':') throw Error(i, "expected ':'");
                i++;
                object v = Value(s, ref i);
                if (!o.ContainsKey(key)) o.Order.Add(key);
                o[key] = v;
                Skip(s, ref i);
                if (i >= s.Length) throw Error(i, "unclosed object");
                if (s[i] == ',') { i++; continue; }
                if (s[i] == '}') { i++; return o; }
                throw Error(i, "expected ',' or '}'");
            }
        }

        private static List<object> ReadArray(string s, ref int i)
        {
            var a = new List<object>();
            i++;
            Skip(s, ref i);
            if (i < s.Length && s[i] == ']') { i++; return a; }
            while (true)
            {
                a.Add(Value(s, ref i));
                Skip(s, ref i);
                if (i >= s.Length) throw Error(i, "unclosed array");
                if (s[i] == ',') { i++; continue; }
                if (s[i] == ']') { i++; return a; }
                throw Error(i, "expected ',' or ']'");
            }
        }

        private static string ReadString(string s, ref int i)
        {
            var sb = new StringBuilder();
            i++;
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                if (i >= s.Length) break;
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
                    case 'u':
                        if (i + 4 > s.Length) throw Error(i, "short \\u escape");
                        sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                        i += 4;
                        break;
                    default: throw Error(i, "bad escape");
                }
            }
            throw Error(i, "unclosed string");
        }

        private static double ReadNumber(string s, ref int i)
        {
            int start = i;
            while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            if (i == start) throw Error(i, "unexpected character '" + s[i] + "'");
            if (!double.TryParse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
                throw Error(start, "bad number");
            return d;
        }
    }
}
