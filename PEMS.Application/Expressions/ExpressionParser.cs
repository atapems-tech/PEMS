using System.Globalization;
using System.Text;

namespace PEMS.Application.Expressions;

public static partial class ExpressionCompiler
{
    private enum T { Number, String, Ident, Punct, End }
    private readonly record struct Token(T Kind, string Text, int Pos, double Number = 0);

    private sealed class Parser
    {
        private static readonly string[] Puncts = ["==", "!=", "<=", ">=", "&&", "||", "(", ")", "[", "]", ",", ".", "?", ":", "+", "-", "*", "/", "%", "!",
            "<", ">"];
        private readonly List<Token> _tokens = [];
        private readonly ExpressionLimits _limits;
        private int _p, _nodes, _depth;

        public Parser(string s, ExpressionLimits limits)
        {
            _limits = limits;
            var i = 0;
            while (i < s.Length)
            {
                var c = s[i];
                if (char.IsWhiteSpace(c)) { i++; continue; }
                if (c is >= '0' and <= '9')
                {
                    var st = i;
                    while (i < s.Length && s[i] is >= '0' and <= '9') i++;
                    if (i + 1 < s.Length && s[i] == '.' && s[i + 1] is >= '0' and <= '9') { i++; while (i < s.Length && s[i] is >= '0' and <= '9') i++; }
                    _tokens.Add(new Token(T.Number, s[st..i], st, double.Parse(s[st..i], CultureInfo.InvariantCulture)));
                    continue;
                }
                if (c is '\'' or '"')
                {
                    var st = i++; var sb = new StringBuilder();
                    while (true)
                    {
                        if (i >= s.Length) throw new ExpressionException("syntax", "A text is not closed.", st);
                        if (s[i] == '\\' && i + 1 < s.Length) { sb.Append(s[i + 1] switch { 'n' => '\n', 't' => '\t', var o => o }); i += 2; continue; }
                        if (s[i] == c) { i++; break; }
                        sb.Append(s[i++]);
                        if (sb.Length > limits.MaxString) throw new ExpressionException("limit-size", "A text in the expression is too long.", st);
                    }
                    _tokens.Add(new Token(T.String, sb.ToString(), st));
                    continue;
                }
                if (char.IsLetter(c) || c == '_')
                {
                    var st = i;
                    while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_')) i++;
                    _tokens.Add(new Token(T.Ident, s[st..i], st));
                    continue;
                }
                var punct = Puncts.FirstOrDefault(p => string.CompareOrdinal(s, i, p, 0, p.Length) == 0);
                if (punct is null) throw new ExpressionException("syntax", $"Unexpected character \"{c}\".", i);
                _tokens.Add(new Token(T.Punct, punct, i));
                i += punct.Length;
            }
            _tokens.Add(new Token(T.End, "", s.Length));
        }

        private Token Peek => _tokens[_p];
        private bool IsPunct(string t) => Peek.Kind == T.Punct && Peek.Text == t;
        private bool IsWord(string t) => Peek.Kind == T.Ident && Peek.Text == t;

        public Node ParseAll()
        {
            var n = ParseTernary();
            if (Peek.Kind != T.End) throw new ExpressionException("syntax", $"Unexpected \"{Peek.Text}\".", Peek.Pos);
            return n;
        }

        private T1 Count<T1>(T1 node)
        {
            if (++_nodes > _limits.MaxNodes) throw new ExpressionException("limit-nodes", $"The expression has more than {_limits.MaxNodes} parts.");
            return node;
        }

        private Node Nested(Func<Node> parse)
        {
            if (++_depth > _limits.MaxDepth) throw new ExpressionException("limit-depth", $"The expression is nested deeper than {_limits.MaxDepth} levels.");
            try { return parse(); } finally { _depth--; }
        }

        private Node ParseTernary()
        {
            var test = ParseOr();
            if (!IsPunct("?")) return test;
            _p++;
            var a = Nested(ParseTernary);
            if (!IsPunct(":")) throw new ExpressionException("syntax", "Expected \":\" in the condition.", Peek.Pos);
            _p++;
            var b = Nested(ParseTernary);
            return Count(new Ternary(test, a, b));
        }

        private Node Chain(Func<Node> side, Func<string?> next)
        {
            var l = side();
            while (next() is { } op) { _p++; l = Count(new Binary(op, l, side())); }
            return l;
        }

        private Node ParseOr() => Chain(ParseAnd, () => IsPunct("||") || IsWord("or") ? "or" : null);

        private Node ParseAnd() => Chain(ParseNot, () => IsPunct("&&") || IsWord("and") ? "and" : null);

        private Node ParseNot()
        {
            if (IsPunct("!") || IsWord("not")) { _p++; return Count(new Unary("not", Nested(ParseNot))); }
            return ParseCompare();
        }

        private Node ParseCompare() => Chain(ParseAdd, () => Peek.Kind == T.Punct && Peek.Text is "==" or "!=" or "<" or "<=" or ">" or ">=" || IsWord("in")
            ? Peek.Text : null);

        private Node ParseAdd() => Chain(ParseMul, () => IsPunct("+") || IsPunct("-") ? Peek.Text : null);

        private Node ParseMul() => Chain(ParseUnary, () => IsPunct("*") || IsPunct("/") || IsPunct("%") ? Peek.Text : null);

        private Node ParseUnary()
        {
            if (IsPunct("-")) { _p++; return Count(new Unary("neg", Nested(ParseUnary))); }
            if (IsPunct("!")) { _p++; return Count(new Unary("not", Nested(ParseUnary))); }
            return ParsePostfix();
        }

        private Node ParsePostfix()
        {
            var n = ParsePrimary();
            while (true)
            {
                if (IsPunct("."))
                {
                    _p++;
                    if (Peek.Kind != T.Ident) throw new ExpressionException("syntax", "Expected a name after \".\".", Peek.Pos);
                    n = Count(new Member(n, Peek.Text)); _p++;
                }
                else if (IsPunct("[")) { _p++; var at = Nested(ParseTernary); Expect("]"); n = Count(new Index(n, at)); }
                else return n;
            }
        }

        private void Expect(string p)
        {
            if (!IsPunct(p)) throw new ExpressionException("syntax", $"Expected \"{p}\".", Peek.Pos);
            _p++;
        }

        private Node ParsePrimary()
        {
            var t = Peek;
            switch (t.Kind)
            {
                case T.Number: _p++; return Count(new Literal(t.Number));
                case T.String: _p++; return Count(new Literal(t.Text));
                case T.Ident:
                    _p++;
                    if (t.Text is "true") return Count(new Literal(true));
                    if (t.Text is "false") return Count(new Literal(false));
                    if (t.Text is "null") return Count(new Literal(null));
                    if (t.Text is "and" or "or" or "not" or "in") throw new ExpressionException("syntax", $"Unexpected \"{t.Text}\".", t.Pos);
                    return IsPunct("(") ? ParseCall(t) : Count(new Ident(t.Text));
                case T.Punct when t.Text == "(":
                    _p++; var inner = Nested(ParseTernary); Expect(")"); return inner;
                case T.Punct when t.Text == "[":
                    _p++; return Count(new ArrayLit(Items("]")));
                default: throw new ExpressionException("syntax", t.Kind == T.End ? "The expression ends too early." : $"Unexpected \"{t.Text}\".", t.Pos);
            }
        }

        private Node ParseCall(Token name)
        {
            _p++;
            var args = Items(")");
            if (!Functions.All.TryGetValue(name.Text, out var function))
                throw new ExpressionException("unknown-function", $"\"{name.Text}\" is not a function.", name.Pos);
            var (min, max) = (function.Min, function.Max);
            if (args.Count < min || args.Count > max)
                throw new ExpressionException("arity",
                    $"{name.Text} takes {(min == max ? min.ToString() : min + " to " + (max == int.MaxValue ? "any number of" : max.ToString()))} argument(s).",
                    name.Pos);
            // the permission is a fixed name, so the caller can resolve every asked one before the expression runs
            if (name.Text == "hasPermission" && args[0] is not Literal { Value: string { Length: > 0 } })
                throw new ExpressionException("syntax", "hasPermission takes one permission name as a text ('Module.Permission').", name.Pos);
            return name.Text switch
            {
                "if" => Chosen(args, a => a),
                "pick" => Chosen(args[1..], word => Count(new Binary("==", args[0], word))),
                "given" => args[..^1].AsEnumerable().Reverse().Aggregate(args[^1],
                    (other, a) => Count(new Call("if", [Count(new Call("isEmpty", [a])), other, a]))),
                _ => Count(new Call(name.Text, args)),
            };
        }

        /// <summary>Pairs of a condition and its value, one <c>if</c> in the other: the value of the first condition that is true, else the last part, or null
        /// when none is left over.</summary>
        private Node Chosen(List<Node> parts, Func<Node, Node> condition)
        {
            var chosen = parts.Count % 2 == 1 ? parts[^1] : Count(new Literal(null));
            for (var i = parts.Count / 2 * 2 - 2; i >= 0; i -= 2) chosen = Count(new Call("if", [condition(parts[i]), parts[i + 1], chosen]));
            return chosen;
        }

        private List<Node> Items(string end)
        {
            var items = new List<Node>();
            if (!IsPunct(end))
                do { items.Add(Nested(ParseTernary)); } while (IsPunct(",") && ++_p > 0);
            Expect(end);
            return items;
        }
    }
}
