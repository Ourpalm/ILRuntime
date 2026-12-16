using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace ILRuntime.Runtime.Debugger
{
    // Parsed once when a breakpoint is bound. No code generation or runtime compiler.
    internal sealed class DebugExpression
    {
        internal readonly string Op;
        internal readonly object Value;
        internal readonly DebugExpression[] Args;

        DebugExpression(string op, object value, params DebugExpression[] args)
        {
            Op = op;
            Value = value;
            Args = args;
        }

        internal static DebugExpression Parse(string text) => new Reader(text).Parse();

        sealed class Reader
        {
            static readonly Regex lex = new Regex(
                @"\G(?:\s+|[\p{L}_][\p{L}\p{Nd}_]*|0[xX][\da-fA-F]+[Ll]?|\d+(?:\.\d+)?(?:[Ee][+-]?\d+)?[fFdDlL]?|" +
                @"""(?:[^""\\]|\\.)*""|'(?:[^'\\]|\\.)'|\?\.|\?\[|\?\?|&&|\|\||==|!=|<=|>=|<<|>>|\+\+|--|.)");
            static readonly Dictionary<string, int> precedence = new Dictionary<string, int>
            {
                {"??", 1}, {"||", 2}, {"&&", 3}, {"|", 4}, {"^", 5}, {"&", 6},
                {"==", 7}, {"!=", 7}, {"<", 8}, {">", 8}, {"<=", 8}, {">=", 8},
                {"<<", 9}, {">>", 9}, {"+", 10}, {"-", 10}, {"*", 11}, {"/", 11}, {"%", 11}
            };
            readonly string source;
            string token = "";
            int pos, depth, count;

            internal Reader(string source)
            {
                this.source = source;
                Advance();
            }

            void Advance()
            {
                while (pos < source.Length)
                {
                    var match = lex.Match(source, pos);
                    if (!match.Success) throw Error();
                    pos += match.Length;
                    if (char.IsWhiteSpace(match.Value[0])) continue;
                    if (++count > 512) throw new FormatException("Expression exceeds 512 tokens.");
                    token = match.Value;
                    return;
                }
                token = "";
            }

            FormatException Error() => new FormatException("Invalid debugger expression at position " + (pos - token.Length));
            bool Take(string text)
            {
                if (text != token) return false;
                Advance();
                return true;
            }

            void Expect(string text)
            {
                if (!Take(text)) throw Error();
            }

            string Identifier()
            {
                string name = token;
                if (name.Length == 0 || (!char.IsLetter(name[0]) && name[0] != '_')) throw Error();
                Advance();
                return name;
            }

            internal DebugExpression Parse()
            {
                var result = Expression(0);
                if (token.Length != 0) throw Error();
                return result;
            }

            DebugExpression Expression(int min)
            {
                if (++depth > 64) throw new FormatException("Expression nesting exceeds 64.");
                var left = Primary();
                while (precedence.TryGetValue(token, out int level) && level >= min)
                {
                    var op = token;
                    Advance();
                    left = new DebugExpression(op, null, left, Expression(op == "??" ? level : level + 1));
                }
                if (min == 0 && Take("?"))
                {
                    var yes = Expression(0);
                    Expect(":");
                    left = new DebugExpression("?:", null, left, yes, Expression(0));
                }
                depth--;
                return left;
            }

            DebugExpression Primary()
            {
                string first = token;
                if (Take("!") || Take("~") || Take("-") || Take("+"))
                    return new DebugExpression("unary", first, Expression(12));
                DebugExpression value;
                if (Take("("))
                {
                    value = Expression(0);
                    Expect(")");
                }
                else if (Take("null")) value = new DebugExpression("literal", null);
                else if (Take("true") || Take("false")) value = new DebugExpression("literal", first == "true");
                else if (first.Length > 0 && (first[0] == '"' || first[0] == '\''))
                {
                    if (first.Length < 2) throw Error();
                    string text;
                    try { text = Regex.Unescape(first.Substring(1, first.Length - 2)); }
                    catch (ArgumentException ex) { throw new FormatException("Invalid escape sequence.", ex); }
                    value = new DebugExpression("literal", first[0] == '"' ? (object)text : text[0]);
                    Advance();
                }
                else if (first.Length > 0 && char.IsDigit(first[0]))
                {
                    try { value = new DebugExpression("literal", Number(first)); }
                    catch (OverflowException e) { throw new FormatException("Number out of range: " + first, e); }
                    Advance();
                }
                else
                {
                    var name = Identifier();
                    value = token == "(" ? Call(new DebugExpression("path", "this"), name, false)
                        : new DebugExpression("path", name);
                }
                while (true)
                {
                    bool conditional = token == "?." || token == "?[";
                    if (Take(".") || Take("?."))
                    {
                        string member = Identifier();
                        if (token == "(") value = Call(value, member, conditional);
                        else if (!conditional && value.Op == "path") value = new DebugExpression("path", value.Value + "." + member);
                        else value = new DebugExpression(conditional ? "?." : ".", member, value);
                    }
                    else if (Take("[") || Take("?["))
                    {
                        value = new DebugExpression(conditional ? "?[" : "[", null, value, Expression(0));
                        Expect("]");
                    }
                    else return value;
                }
            }

            DebugExpression Call(DebugExpression target, string name, bool conditional)
            {
                Expect("(");
                var args = new List<DebugExpression> { target };
                if (!Take(")"))
                {
                    do { args.Add(Expression(0)); } while (Take(","));
                    Expect(")");
                }
                return new DebugExpression(conditional ? "?call" : "call", name, args.ToArray());
            }

            static object Number(string s)
            {
                var culture = CultureInfo.InvariantCulture;
                var suffix = char.ToLowerInvariant(s[s.Length - 1]);
                if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                {
                    if (suffix == 'l') return Convert.ToInt64(s.Substring(2, s.Length - 3), 16);
                    return Convert.ToInt32(s.Substring(2), 16);
                }
                if (suffix == 'f') return float.Parse(s.Substring(0, s.Length - 1), culture);
                if (suffix == 'd') return double.Parse(s.Substring(0, s.Length - 1), culture);
                if (suffix == 'l') return long.Parse(s.Substring(0, s.Length - 1), culture);
                if (s.Contains(".") || s.Contains("e") || s.Contains("E")) return double.Parse(s, culture);
                if (int.TryParse(s, NumberStyles.None, culture, out int i)) return i;
                return long.Parse(s, culture);
            }
        }
    }
}
