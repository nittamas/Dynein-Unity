#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Dynein
{
    /// <summary>
    /// <para>
    /// Minimal JSON reader and writer for the runtime format. Deserialize returns dictionaries, lists,
    /// strings, long, double, bool or null without external dependencies.
    /// </para>
    /// <para>
    /// ランタイムフォーマット(JSONテキスト)の読み書き。 外部ライブラリ非依存の最小実装。 Deserialize の結果は Dictionary&lt;string, object&gt; /
    /// List&lt;object&gt; / string / long / double / bool / null。
    /// </para>
    /// </summary>
    public static class GraphJson
    {
        public static object? Deserialize(string json)
        {
            if (json == null) throw new ArgumentNullException(nameof(json));
            var parser = new Parser(json);
            var value = parser.ParseValue();
            parser.SkipWhiteSpace();
            if (!parser.IsEnd) throw parser.Error("Unexpected trailing characters");
            return value;
        }

        public static string Serialize(object? value, bool pretty = false)
        {
            var sb = new StringBuilder();
            WriteValue(sb, value, pretty, 0);
            return sb.ToString();
        }

        struct Parser
        {
            readonly string text;
            int pos;

            public Parser(string text) { this.text = text; pos = 0; }

            public bool IsEnd => pos >= text.Length;

            public GraphFormatException Error(string message)
                => new($"JSON parse error (position {pos}): {message}");

            public void SkipWhiteSpace()
            {
                while (pos < text.Length)
                {
                    var c = text[pos];
                    if (c is ' ' or '\t' or '\n' or '\r') pos++;
                    else break;
                }
            }

            char Peek()
            {
                if (IsEnd) throw Error("Unexpected end of input");
                return text[pos];
            }

            char Next() { var c = Peek(); pos++; return c; }

            void Expect(char expected)
            {
                var c = Next();
                if (c != expected) throw Error($"Expected '{expected}', found '{c}'");
            }

            public object? ParseValue()
            {
                SkipWhiteSpace();
                var c = Peek();
                switch (c)
                {
                    case '{': return ParseObject();
                    case '[': return ParseArray();
                    case '"': return ParseString();
                    case 't': ExpectWord("true"); return true;
                    case 'f': ExpectWord("false"); return false;
                    case 'n': ExpectWord("null"); return null;
                    default:
                        if (c == '-' || (c >= '0' && c <= '9')) return ParseNumber();
                        throw Error($"Invalid character '{c}'");
                }
            }

            void ExpectWord(string word)
            {
                foreach (var w in word) Expect(w);
            }

            Dictionary<string, object?> ParseObject()
            {
                Expect('{');
                var result = new Dictionary<string, object?>();
                SkipWhiteSpace();
                if (Peek() == '}') { pos++; return result; }
                while (true)
                {
                    SkipWhiteSpace();
                    var key = ParseString();
                    SkipWhiteSpace();
                    Expect(':');
                    result[key] = ParseValue();
                    SkipWhiteSpace();
                    var c = Next();
                    if (c == '}') return result;
                    if (c != ',') throw Error($"Expected ',' or '}}', found '{c}'");
                }
            }

            List<object?> ParseArray()
            {
                Expect('[');
                var result = new List<object?>();
                SkipWhiteSpace();
                if (Peek() == ']') { pos++; return result; }
                while (true)
                {
                    result.Add(ParseValue());
                    SkipWhiteSpace();
                    var c = Next();
                    if (c == ']') return result;
                    if (c != ',') throw Error($"Expected ',' or ']', found '{c}'");
                }
            }

            string ParseString()
            {
                Expect('"');
                var sb = new StringBuilder();
                while (true)
                {
                    var c = Next();
                    if (c == '"') return sb.ToString();
                    if (c == '\\')
                    {
                        var e = Next();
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
                                int code = 0;
                                for (int i = 0; i < 4; i++)
                                {
                                    var h = Next();
                                    code = code * 16 + (h switch
                                    {
                                        >= '0' and <= '9' => h - '0',
                                        >= 'a' and <= 'f' => h - 'a' + 10,
                                        >= 'A' and <= 'F' => h - 'A' + 10,
                                        _ => throw Error($"Invalid \\u escape '{h}'"),
                                    });
                                }
                                sb.Append((char)code);
                                break;
                            default: throw Error($"Invalid escape '\\{e}'");
                        }
                    }
                    else sb.Append(c);
                }
            }

            object ParseNumber()
            {
                int start = pos;
                bool isInteger = true;
                if (Peek() == '-') pos++;
                while (!IsEnd)
                {
                    var c = text[pos];
                    if (c >= '0' && c <= '9') { pos++; continue; }
                    if (c is '.' or 'e' or 'E' or '+' or '-') { isInteger = false; pos++; continue; }
                    break;
                }
                var s = text.Substring(start, pos - start);
                if (isInteger && long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l)) return l;
                if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return d;
                throw Error($"Invalid number '{s}'");
            }
        }

        static void WriteValue(StringBuilder sb, object? value, bool pretty, int depth)
        {
            switch (value)
            {
                case null: sb.Append("null"); break;
                case bool b: sb.Append(b ? "true" : "false"); break;
                case string s: WriteString(sb, s); break;
                case float f: sb.Append(f.ToString("R", CultureInfo.InvariantCulture)); break;
                case double d: sb.Append(d.ToString("R", CultureInfo.InvariantCulture)); break;
                case int or long or short or byte or uint or ulong:
                    sb.Append(Convert.ToString(value, CultureInfo.InvariantCulture)); break;
                case IDictionary dict: WriteObject(sb, dict, pretty, depth); break;
                case IEnumerable list: WriteArray(sb, list, pretty, depth); break;
                default: WriteString(sb, value.ToString() ?? ""); break;
            }
        }

        static void WriteObject(StringBuilder sb, IDictionary dict, bool pretty, int depth)
        {
            sb.Append('{');
            bool first = true;
            foreach (DictionaryEntry entry in dict)
            {
                if (!first) sb.Append(',');
                first = false;
                NewLineIndent(sb, pretty, depth + 1);
                WriteString(sb, entry.Key.ToString() ?? "");
                sb.Append(pretty ? ": " : ":");
                WriteValue(sb, entry.Value, pretty, depth + 1);
            }
            if (!first) NewLineIndent(sb, pretty, depth);
            sb.Append('}');
        }

        static void WriteArray(StringBuilder sb, IEnumerable list, bool pretty, int depth)
        {
            sb.Append('[');
            bool first = true;
            foreach (var item in list)
            {
                if (!first) sb.Append(pretty ? ", " : ",");
                first = false;
                WriteValue(sb, item, pretty, depth + 1);
            }
            sb.Append(']');
        }

        static void NewLineIndent(StringBuilder sb, bool pretty, int depth)
        {
            if (!pretty) return;
            sb.Append('\n');
            sb.Append(' ', depth * 2);
        }

        static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (var c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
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
    }

    /// <summary>
    /// <para>
    /// Exception raised when parsing or validating the runtime format.
    /// </para>
    /// <para>
    /// ランタイムフォーマットの解析・検証で発生するエラー
    /// </para>
    /// </summary>
    public class GraphFormatException : Exception
    {
        public GraphFormatException(string message) : base(message) { }
    }
}
