using System.Globalization;
using System.Text;
using Lx = System.Linq.Expressions;

namespace PEMS.Application.Expressions;

// SCRUM-39 (#15), ADR-0015: the expression language of the definitions (visible, required, readonly, validation conditions, computed values).
// A small language with no statements, no loops, no assignment and no calls into .NET: only the functions below. The same grammar and semantics are
// implemented in the browser (PEMS.UI/wwwroot/pems-expr.js); tools/js-tests/expression-cases.json is run by both, so one expression gives one result everywhere.

public sealed class ExpressionLimits
{
    public int MaxLength { get; init; } = 2000;
    public int MaxNodes { get; init; } = 500;
    public int MaxDepth { get; init; } = 32;
    public int MaxSteps { get; init; } = 10_000;
    public int MaxString { get; init; } = 10_000;
    public int MaxArray { get; init; } = 1_000;
}

public sealed class ExpressionException(string code, string message, int position = -1) : Exception(message)
{
    /// <summary>A short stable code: syntax, unknown-variable, unknown-function, arity, type, divide-by-zero, limit-length, limit-nodes, limit-depth, limit-steps, limit-size.</summary>
    public string Code { get; } = code;
    public int Position { get; } = position;
}

/// <summary>The values an expression can see (<c>values.status</c>, <c>user.roles</c>, <c>request.culture</c> ...) and the clock (<c>today()</c> comes from here, so a result is repeatable).</summary>
public sealed class ExpressionContext(IReadOnlyDictionary<string, object?> roots, DateTime now)
{
    /// <summary>The roots in the value model of the language (converted once here, not at every read).</summary>
    public IReadOnlyDictionary<string, object?> Roots { get; } = roots.ToDictionary(p => p.Key, p => ExpressionValues.Normalize(p.Value), StringComparer.Ordinal);
    public DateTime Now { get; } = now;
    /// <summary>
    /// SCRUM-1250 (wave 2, P10): the permissions the caller resolved for the user, for <c>hasPermission('X.Y')</c> (the names an expression asks are <see cref="CompiledExpression.Permissions"/>, so
    /// they are resolved once). Not given: the list <c>user.permissions</c> of the roots answers, and without it the answer is false.
    /// </summary>
    public IReadOnlyCollection<string>? Permissions { get; init; }
}

/// <summary>Turns JSON and .NET values into the value model of the language: null, bool, double, string, list, dictionary.</summary>
public static class ExpressionValues
{
    public static object? FromJson(System.Text.Json.Nodes.JsonNode? node) => node switch
    {
        null => null,
        System.Text.Json.Nodes.JsonObject o => o.ToDictionary(p => p.Key, p => FromJson(p.Value), StringComparer.Ordinal),
        System.Text.Json.Nodes.JsonArray a => a.Select(FromJson).ToList(),
        System.Text.Json.Nodes.JsonValue v => v.GetValueKind() switch
        {
            System.Text.Json.JsonValueKind.True => true,
            System.Text.Json.JsonValueKind.False => false,
            System.Text.Json.JsonValueKind.Number => v.GetValue<double>(),
            System.Text.Json.JsonValueKind.String => v.GetValue<string>(),
            _ => null
        },
        _ => null
    };

    public static object? Normalize(object? v) => v switch
    {
        null => null,
        bool or string => v,
        double => v,
        int or long or short or byte or float or decimal => Convert.ToDouble(v, CultureInfo.InvariantCulture),
        DateTime d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        System.Text.Json.Nodes.JsonNode n => FromJson(n),
        IReadOnlyDictionary<string, object?> d => d.ToDictionary(p => p.Key, p => Normalize(p.Value), StringComparer.Ordinal),
        System.Collections.IEnumerable e => e.Cast<object?>().Select(Normalize).ToList(),
        _ => v.ToString()
    };
}

public static partial class ExpressionCompiler
{
    /// <summary>Parses and checks an expression. <paramref name="allowedRoots"/> are the variable names the place of use provides; an unknown one is an error at load, not at run time.</summary>
    public static CompiledExpression Compile(string source, IReadOnlyCollection<string>? allowedRoots = null, ExpressionLimits? limits = null)
    {
        limits ??= new ExpressionLimits();
        if (source.Length > limits.MaxLength) throw new ExpressionException("limit-length", $"The expression is longer than {limits.MaxLength} characters.");
        var parser = new Parser(source, limits);
        var root = parser.ParseAll();
        var roots = new SortedSet<string>(StringComparer.Ordinal);
        Collect(root, roots);
        if (allowedRoots is not null)
            foreach (var r in roots)
                if (!allowedRoots.Contains(r)) throw new ExpressionException("unknown-variable", $"\"{r}\" is not a variable here (available: {string.Join(", ", allowedRoots.OrderBy(x => x, StringComparer.Ordinal))}).");
        var permissions = new SortedSet<string>(StringComparer.Ordinal);
        Asked(root, permissions);
        return new CompiledExpression(source, root, roots, limits) { Permissions = permissions };
    }

    // SCRUM-1250 (wave 2, P10): the permission names hasPermission('X.Y') asks (a literal, checked by the parser)
    private static void Asked(Node n, SortedSet<string> permissions)
    {
        switch (n)
        {
            case Member m: Asked(m.Target, permissions); break;
            case Index x: Asked(x.Target, permissions); Asked(x.At, permissions); break;
            case Unary u: Asked(u.Operand, permissions); break;
            case Binary b: Asked(b.Left, permissions); Asked(b.Right, permissions); break;
            case Ternary t: Asked(t.Test, permissions); Asked(t.Then, permissions); Asked(t.Else, permissions); break;
            case ArrayLit a: foreach (var e in a.Items) Asked(e, permissions); break;
            case Call c:
                if (c.Name == "hasPermission" && c.Args[0] is Literal { Value: string name }) permissions.Add(name);
                foreach (var a in c.Args) Asked(a, permissions);
                break;
        }
    }

    public static bool TryCompile(string source, out CompiledExpression? compiled, out ExpressionException? error, IReadOnlyCollection<string>? allowedRoots = null, ExpressionLimits? limits = null)
    {
        try { compiled = Compile(source, allowedRoots, limits); error = null; return true; }
        catch (ExpressionException ex) { compiled = null; error = ex; return false; }
    }

    private static void Collect(Node n, SortedSet<string> roots)
    {
        switch (n)
        {
            case Ident i: roots.Add(i.Name); break;
            case Member m: Collect(m.Target, roots); break;
            case Index x: Collect(x.Target, roots); Collect(x.At, roots); break;
            case Unary u: Collect(u.Operand, roots); break;
            case Binary b: Collect(b.Left, roots); Collect(b.Right, roots); break;
            case Ternary t: Collect(t.Test, roots); Collect(t.Then, roots); Collect(t.Else, roots); break;
            case Call c: foreach (var a in c.Args) Collect(a, roots); break;
            case ArrayLit a: foreach (var e in a.Items) Collect(e, roots); break;
        }
    }

    private static IEnumerable<Node> Parts(Node n) => n switch
    {
        Member m => [m.Target],
        Index x => [x.Target, x.At],
        Unary u => [u.Operand],
        Binary b => [b.Left, b.Right],
        Ternary t => [t.Test, t.Then, t.Else],
        Call c => c.Args,
        ArrayLit a => a.Items,
        _ => [],
    };

    // SCRUM-1066: the names read directly under a root (root.name, root['name']); true when the root is also read another way (alone, or by a name only the run knows)
    internal static bool Named(Node n, string root, ISet<string> names)
    {
        switch (n)
        {
            case Member { Target: Ident i } m when i.Name == root: names.Add(m.Name); return false;
            case Index { Target: Ident i, At: Literal { Value: string name } } when i.Name == root: names.Add(name); return false;
            case Ident i: return i.Name == root;
        }
        var whole = false;
        foreach (var part in Parts(n)) whole |= Named(part, root, names);
        return whole;
    }

    // ---- syntax tree
    internal abstract record Node;
    internal sealed record Literal(object? Value) : Node;
    internal sealed record Ident(string Name) : Node;
    internal sealed record Member(Node Target, string Name) : Node;
    internal sealed record Index(Node Target, Node At) : Node;
    internal sealed record Unary(string Op, Node Operand) : Node;
    internal sealed record Binary(string Op, Node Left, Node Right) : Node;
    internal sealed record Ternary(Node Test, Node Then, Node Else) : Node;
    internal sealed record Call(string Name, IReadOnlyList<Node> Args) : Node;
    internal sealed record ArrayLit(IReadOnlyList<Node> Items) : Node;

    private enum T { Number, String, Ident, Punct, End }
    private readonly record struct Token(T Kind, string Text, int Pos, double Number = 0);

    private sealed class Parser
    {
        private static readonly string[] Puncts = ["==", "!=", "<=", ">=", "&&", "||", "(", ")", "[", "]", ",", ".", "?", ":", "+", "-", "*", "/", "%", "!", "<", ">"];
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

        private Node ParseOr()
        {
            var l = ParseAnd();
            while (IsPunct("||") || IsWord("or")) { _p++; l = Count(new Binary("or", l, ParseAnd())); }
            return l;
        }

        private Node ParseAnd()
        {
            var l = ParseNot();
            while (IsPunct("&&") || IsWord("and")) { _p++; l = Count(new Binary("and", l, ParseNot())); }
            return l;
        }

        private Node ParseNot()
        {
            if (IsPunct("!") || IsWord("not")) { _p++; return Count(new Unary("not", Nested(ParseNot))); }
            return ParseCompare();
        }

        private Node ParseCompare()
        {
            var l = ParseAdd();
            while (true)
            {
                string? op = null;
                if (Peek.Kind == T.Punct && Peek.Text is "==" or "!=" or "<" or "<=" or ">" or ">=") op = Peek.Text;
                else if (IsWord("in")) op = "in";
                if (op is null) return l;
                _p++;
                l = Count(new Binary(op, l, ParseAdd()));
            }
        }

        private Node ParseAdd()
        {
            var l = ParseMul();
            while (IsPunct("+") || IsPunct("-")) { var op = Peek.Text; _p++; l = Count(new Binary(op, l, ParseMul())); }
            return l;
        }

        private Node ParseMul()
        {
            var l = ParseUnary();
            while (IsPunct("*") || IsPunct("/") || IsPunct("%")) { var op = Peek.Text; _p++; l = Count(new Binary(op, l, ParseUnary())); }
            return l;
        }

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
                    if (IsPunct("("))
                    {
                        _p++;
                        var args = new List<Node>();
                        if (!IsPunct(")"))
                            do { args.Add(Nested(ParseTernary)); } while (IsPunct(",") && ++_p > 0);
                        Expect(")");
                        if (!Functions.Arity.TryGetValue(t.Text, out var ar)) throw new ExpressionException("unknown-function", $"\"{t.Text}\" is not a function.", t.Pos);
                        if (args.Count < ar.Min || args.Count > ar.Max) throw new ExpressionException("arity", $"{t.Text} takes {(ar.Min == ar.Max ? ar.Min.ToString() : ar.Min + " to " + (ar.Max == int.MaxValue ? "any number of" : ar.Max.ToString()))} argument(s).", t.Pos);
                        // SCRUM-1250 (wave 2, P10): the permission is a fixed name, so the caller can resolve every asked one before the expression runs
                        if (t.Text == "hasPermission" && args[0] is not Literal { Value: string { Length: > 0 } }) throw new ExpressionException("syntax", "hasPermission takes one permission name as a text ('Module.Permission').", t.Pos);
                        return Count(new Call(t.Text, args));
                    }
                    return Count(new Ident(t.Text));
                case T.Punct when t.Text == "(":
                    _p++; var inner = Nested(ParseTernary); Expect(")"); return inner;
                case T.Punct when t.Text == "[":
                    _p++;
                    var items = new List<Node>();
                    if (!IsPunct("]"))
                        do { items.Add(Nested(ParseTernary)); } while (IsPunct(",") && ++_p > 0);
                    Expect("]");
                    return Count(new ArrayLit(items));
                default: throw new ExpressionException("syntax", t.Kind == T.End ? "The expression ends too early." : $"Unexpected \"{t.Text}\".", t.Pos);
            }
        }
    }

    // ---- functions (name -> arity); the implementations are in the evaluator
    internal static class Functions
    {
        public static readonly Dictionary<string, (int Min, int Max)> Arity = new(StringComparer.Ordinal)
        {
            ["isEmpty"] = (1, 1), ["len"] = (1, 1), ["contains"] = (2, 2), ["startsWith"] = (2, 2), ["endsWith"] = (2, 2), ["isLetter"] = (1, 1),
            ["lower"] = (1, 1), ["upper"] = (1, 1), ["trim"] = (1, 1), ["normalize"] = (1, 1), ["number"] = (1, 1), ["text"] = (1, 1),
            ["round"] = (1, 2), ["roundEven"] = (1, 2), ["abs"] = (1, 1), ["min"] = (1, int.MaxValue), ["max"] = (1, int.MaxValue), ["sum"] = (1, 1),
            ["coalesce"] = (1, int.MaxValue), ["if"] = (3, 3),
            ["today"] = (0, 0), ["year"] = (1, 1), ["month"] = (1, 1), ["day"] = (1, 1), ["addDays"] = (2, 2), ["diffDays"] = (2, 2),
            ["jalaliYear"] = (1, 1), ["jalaliMonth"] = (1, 1), ["jalaliDay"] = (1, 1),
            ["tokens"] = (1, int.MaxValue), ["except"] = (2, 2),   // SCRUM-1145
            ["fillTokens"] = (3, int.MaxValue), ["fillTokensHtml"] = (3, int.MaxValue),   // SCRUM-1080
            // SCRUM-1250 (wave 2, P10)
            ["addWorkingDays"] = (2, 3), ["now"] = (0, 0), ["left"] = (2, 2), ["right"] = (2, 2), ["padLeft"] = (2, 3), ["digits"] = (1, 1), ["alphanumeric"] = (1, 1), ["collapse"] = (1, 1), ["plainText"] = (1, 1),
            ["before"] = (2, 2), ["after"] = (2, 2), ["without"] = (3, 3), ["matches"] = (2, 2), ["isUrl"] = (1, 1), ["hasRole"] = (1, 1), ["hasPermission"] = (1, 1),
            ["diffHours"] = (2, 2),   // SCRUM-1373: the hours from the second date-time to the first
            ["addHours"] = (2, 2),   // SCRUM-1250 (wave 3): a date-time plus hours
            ["localTime"] = (1, 1),   // SCRUM-1133: a universal date-time in the time of the server
            ["replace"] = (3, 3),   // SCRUM-1350: every occurrence of a text in a text
            ["firstMatch"] = (2, 2),   // SCRUM-1349: the first part of a text that fits a pattern
            ["grouped"] = (1, 2)   // SCRUM-1364: a number as a text with thousands commas
        };
    }

    internal static class Eval
    {
        public sealed class Run(ExpressionContext ctx, ExpressionLimits limits)
        {
            public ExpressionContext Ctx { get; } = ctx;
            public ExpressionLimits Limits { get; } = limits;
            public int Steps;
            public void Step() { if (++Steps > Limits.MaxSteps) throw new ExpressionException("limit-steps", $"The expression needed more than {Limits.MaxSteps} steps."); }
        }

        public static object? Eval1(Node n, Run r)
        {
            r.Step();
            switch (n)
            {
                case Literal l: return l.Value;
                case Ident i: return r.Ctx.Roots.TryGetValue(i.Name, out var v) ? v : null;
                case Member m: return Get(Eval1(m.Target, r), m.Name);
                case Index x: return GetAt(Eval1(x.Target, r), Eval1(x.At, r));
                case ArrayLit a:
                    if (a.Items.Count > r.Limits.MaxArray) throw new ExpressionException("limit-size", "A list in the expression is too long.");
                    return a.Items.Select(e => Eval1(e, r)).ToList();
                case Unary u: return UnaryOp(u, Eval1(u.Operand, r));
                case Ternary t: return Truth(Eval1(t.Test, r), "condition") ? Eval1(t.Then, r) : Eval1(t.Else, r);
                case Binary b: return BinaryOp(b, r);
                case Call c: return CallFn(c, r);
            }
            throw new ExpressionException("syntax", "Unknown expression part.");
        }

        private static bool Truth(object? v, string what)
        {
            if (v is null) return false;
            if (v is bool b) return b;
            throw new ExpressionException("type", $"A {what} must be true or false, not {Kind(v)}.");
        }

        private static string Kind(object? v) => v switch { null => "nothing", bool => "a boolean", double => "a number", string => "a text", System.Collections.IList => "a list", _ => "an object" };

        private static object? Get(object? target, string name)
            => target is IReadOnlyDictionary<string, object?> d && d.TryGetValue(name, out var v) ? v
             : target is Dictionary<string, object?> d2 && d2.TryGetValue(name, out var v2) ? v2
             : target is System.Collections.IList l && name == "length" ? (double)l.Count
             : target is string s && name == "length" ? (double)s.Length : null;

        private static object? GetAt(object? target, object? at)
        {
            if (target is System.Collections.IList list && at is double d) { var i = (int)d; return d == i && i >= 0 && i < list.Count ? list[i] : null; }
            if (target is IReadOnlyDictionary<string, object?> m && at is string k) return m.TryGetValue(k, out var v) ? v : null;
            if (target is Dictionary<string, object?> m2 && at is string k2) return m2.TryGetValue(k2, out var v2) ? v2 : null;
            return null;
        }

        private static object? UnaryOp(Unary u, object? v)
        {
            if (u.Op == "not") return !Truth(v, "condition");
            if (v is null) return null;
            if (v is double d) return -d;
            throw new ExpressionException("type", $"A minus needs a number, not {Kind(v)}.");
        }

        public static bool Equal(object? a, object? b) => (a, b) switch
        {
            (null, null) => true,
            (bool x, bool y) => x == y,
            (double x, double y) => x == y,
            (string x, string y) => string.Equals(x, y, StringComparison.Ordinal),
            _ => false
        };

        private static object? BinaryOp(Binary b, Run r)
        {
            if (b.Op == "and") { var l = Truth(Eval1(b.Left, r), "condition"); return l && Truth(Eval1(b.Right, r), "condition"); }
            if (b.Op == "or") { var l = Truth(Eval1(b.Left, r), "condition"); return l || Truth(Eval1(b.Right, r), "condition"); }
            var left = Eval1(b.Left, r); var right = Eval1(b.Right, r);
            switch (b.Op)
            {
                case "==": return Equal(left, right);
                case "!=": return !Equal(left, right);
                case "in":
                    if (right is string hay && left is string needle) return hay.Contains(needle, StringComparison.Ordinal);
                    if (right is System.Collections.IList list) return list.Cast<object?>().Any(e => Equal(left, e));
                    return false;
                case "<" or "<=" or ">" or ">=":
                    if (left is null || right is null) return false;
                    int cmp;
                    if (left is double x && right is double y) cmp = x.CompareTo(y);
                    else if (left is string s && right is string t) cmp = string.CompareOrdinal(s, t);
                    else throw new ExpressionException("type", $"Cannot compare {Kind(left)} with {Kind(right)}.");
                    return b.Op switch { "<" => cmp < 0, "<=" => cmp <= 0, ">" => cmp > 0, _ => cmp >= 0 };
            }
            if (left is null || right is null) return null;
            if (b.Op == "+" && left is string ls && right is string rs)
            {
                if ((long)ls.Length + rs.Length > r.Limits.MaxString) throw new ExpressionException("limit-size", "A text in the expression became too long.");
                return ls + rs;
            }
            if (left is double a && right is double c)
                return b.Op switch
                {
                    "+" => a + c, "-" => a - c, "*" => a * c,
                    "/" => c == 0 ? throw new ExpressionException("divide-by-zero", "Division by zero.") : a / c,
                    "%" => c == 0 ? throw new ExpressionException("divide-by-zero", "Division by zero.") : a % c,
                    _ => throw new ExpressionException("syntax", "Unknown operator.")
                };
            throw new ExpressionException("type", $"\"{b.Op}\" needs two numbers (or two texts for +), not {Kind(left)} and {Kind(right)}.");
        }

        private static string Str(object? v, string fn)
            => v is null ? "" : v as string ?? throw new ExpressionException("type", $"{fn} needs a text, not {Kind(v)}.");

        private static double Num(object? v, string fn)
            => v is double d ? d : throw new ExpressionException("type", $"{fn} needs a number, not {Kind(v)}.");

        public static string NumberText(double d) => d == Math.Floor(d) && Math.Abs(d) < 1e15 ? ((long)d).ToString(CultureInfo.InvariantCulture) : d.ToString("R", CultureInfo.InvariantCulture);

        private static readonly HashSet<string> InlineTags = new(StringComparer.OrdinalIgnoreCase) { "a", "b", "i", "u", "s", "em", "strong", "span", "font", "sub", "sup", "small", "mark", "code" };

        private static string TagName(ReadOnlySpan<char> tag)
        {
            var name = tag.TrimStart('/');
            var end = name.IndexOfAny(" \t\r\n/");
            return (end < 0 ? name : name[..end]).ToString();
        }

        /// <summary>SCRUM-1082: the words of a rich text: a block tag (p, div, li, br ...) is a space and a tag inside a line (b, span, a ...) is nothing, the entities an editor writes are their characters, white space is one space.</summary>
        public static string HtmlText(string html)
        {
            var text = new StringBuilder(html.Length);
            var inTag = false;
            var start = 0;
            var last = html.LastIndexOf('>');
            for (var i = 0; i < html.Length; i++)
            {
                if (inTag) { if (html[i] == '>') { inTag = false; if (!InlineTags.Contains(TagName(html.AsSpan(start, i - start)))) text.Append(' '); } }
                else if (html[i] == '<' && i < last) { inTag = true; start = i + 1; }
                else text.Append(html[i]);
            }
            var plain = text.ToString().Replace("&nbsp;", " ", StringComparison.Ordinal).Replace("&#160;", " ", StringComparison.Ordinal).Replace("&lt;", "<", StringComparison.Ordinal).Replace("&gt;", ">", StringComparison.Ordinal)
                .Replace("&quot;", "\"", StringComparison.Ordinal).Replace("&#39;", "'", StringComparison.Ordinal).Replace("&amp;", "&", StringComparison.Ordinal);
            return string.Join(' ', plain.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        }

        public static string Normalize(string s)
        {
            var sb = new StringBuilder(s.Length);
            foreach (var ch in s)
            {
                if (ch == 'ي' || ch == 'ى') sb.Append('ی');
                else if (ch == 'ك') sb.Append('ک');
                else if (ch is 'ـ' or '‌' or '​' or '‍') continue;
                else if (ch is >= '۰' and <= '۹') sb.Append((char)('0' + (ch - '۰')));
                else if (ch is >= '٠' and <= '٩') sb.Append((char)('0' + (ch - '٠')));
                else sb.Append(ch);
            }
            var t = System.Text.RegularExpressions.Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
            return t.ToLowerInvariant();
        }

        private static bool TryDate(object? v, out DateTime d)
        {
            d = default;
            if (v is not string s || s.Length < 10) return false;
            return DateTime.TryParseExact(s[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d);
        }

        private static bool TryMoment(object? v, out DateTime d)
        {
            d = default;
            return v is string { Length: >= 10 } s && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out d);
        }

        private static string Iso(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        private static readonly System.Text.RegularExpressions.Regex TokenPattern = new(@"\{\{\s*([A-Za-z]+)\s*\}\}", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

        private static object? CallFn(Call c, Run r)
        {
            if (c.Name == "if") return Truth(Eval1(c.Args[0], r), "condition") ? Eval1(c.Args[1], r) : Eval1(c.Args[2], r);
            if (c.Name == "coalesce") { foreach (var a in c.Args) { var v = Eval1(a, r); if (v is not null) return v; } return null; }
            var args = c.Args.Select(a => Eval1(a, r)).ToList();
            switch (c.Name)
            {
                case "isEmpty": return args[0] is null || (args[0] is string es && string.IsNullOrWhiteSpace(es)) || (args[0] is System.Collections.IList el && el.Count == 0);
                case "len": return args[0] switch { null => 0d, string ls => (double)ls.Length, System.Collections.IList ll => (double)ll.Count, _ => throw new ExpressionException("type", $"len needs a text or a list, not {Kind(args[0])}.") };
                case "contains":
                    if (args[0] is string h && args[1] is string n) return h.Contains(n, StringComparison.Ordinal);
                    if (args[0] is System.Collections.IList list) return list.Cast<object?>().Any(e => Equal(e, args[1]));
                    return false;
                case "startsWith": return args[0] is string a1 && args[1] is string b1 && a1.StartsWith(b1, StringComparison.Ordinal);
                case "endsWith": return args[0] is string a2 && args[1] is string b2 && a2.EndsWith(b2, StringComparison.Ordinal);
                // SCRUM-1093: a non-empty text whose every character (Unicode code point) is a letter, in any script
                case "isLetter": return args[0] is string il && il.Length > 0 && il.EnumerateRunes().All(System.Text.Rune.IsLetter);
                case "lower": return args[0] is null ? null : Str(args[0], "lower").ToLowerInvariant();
                case "upper": return args[0] is null ? null : Str(args[0], "upper").ToUpperInvariant();
                case "trim": return args[0] is null ? null : Str(args[0], "trim").Trim();
                case "normalize": return args[0] is null ? null : Normalize(Str(args[0], "normalize"));
                case "number":
                    if (args[0] is double) return args[0];
                    if (args[0] is string ns)
                    {
                        var t = Normalize(ns);
                        return t.Length > 0 && System.Text.RegularExpressions.Regex.IsMatch(t, @"^-?\d+(\.\d+)?$") ? double.Parse(t, CultureInfo.InvariantCulture) : null;
                    }
                    return null;
                case "text": return args[0] switch { null => "", bool tb => tb ? "true" : "false", double td => NumberText(td), string ts => ts, _ => throw new ExpressionException("type", $"text cannot show {Kind(args[0])}.") };
                case "round" or "roundEven":   // an exact half goes away from zero; roundEven (SCRUM-1385): to the even neighbour
                    if (args[0] is null) return null;
                    var digits = args.Count > 1 ? (int)Num(args[1], c.Name) : 0;
                    if (digits is < 0 or > 6) throw new ExpressionException("type", $"{c.Name} takes 0 to 6 digits.");
                    var f = Math.Pow(10, digits); var x = Num(args[0], c.Name);
                    if (c.Name == "roundEven") return Math.Round(x * f, MidpointRounding.ToEven) / f;
                    return Math.Sign(x) * Math.Floor(Math.Abs(x) * f + 0.5) / f;
                case "grouped":   // SCRUM-1364: 1234567.5 -> "1,234,568"; the second argument is the number of decimals (0 to 6, none when left out), rounded as round does
                {
                    if (args[0] is null) return null;
                    var places = args.Count > 1 ? (int)Num(args[1], "grouped") : 0;
                    if (places is < 0 or > 6) throw new ExpressionException("type", "grouped takes 0 to 6 digits.");
                    var scale = Math.Pow(10, places); var amount = Num(args[0], "grouped");
                    if (Math.Abs(amount) >= 1e15) throw new ExpressionException("type", "grouped takes a number below 1e15.");
                    return (Math.Sign(amount) * Math.Floor(Math.Abs(amount) * scale + 0.5) / scale + 0d).ToString("N" + places.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);   // + 0: no "-0"
                }
                case "abs": return args[0] is null ? null : Math.Abs(Num(args[0], "abs"));
                case "min" or "max":
                    var given = args.Where(a => a is not null).ToList();
                    if (given.Count > 0 && given.All(a => a is string))   // SCRUM-1082: of texts, so of dates too: the first or the last in the order "<" uses
                    {
                        var texts = given.Cast<string>().OrderBy(s => s, StringComparer.Ordinal).ToList();
                        return c.Name == "min" ? texts[0] : texts[^1];
                    }
                    var nums = given.Select(a => Num(a, c.Name)).ToList();
                    return nums.Count == 0 ? null : c.Name == "min" ? nums.Min() : nums.Max();
                case "sum": return args[0] is System.Collections.IList sl ? sl.Cast<object?>().Where(e => e is not null).Sum(e => Num(e, "sum")) : null;
                case "today": return Iso(r.Ctx.Now);
                case "year" or "month" or "day":
                    if (!TryDate(args[0], out var dt)) return null;
                    return c.Name == "year" ? dt.Year : c.Name == "month" ? dt.Month : (double)dt.Day;
                case "addDays": return TryDate(args[0], out var d0) && args[1] is double n1 ? Iso(d0.AddDays(n1)) : null;
                case "diffDays": return TryDate(args[0], out var da) && TryDate(args[1], out var db) ? (da - db).TotalDays : null;
                // SCRUM-1145: the distinct {{name}} tokens (letters only, as the letter templates read them) of one or more texts, in order of first use; a null text has none
                case "tokens": return args.Where(a => a is not null).SelectMany(a => TokenPattern.Matches(Str(a, "tokens")).Select(m => m.Groups[1].Value)).Distinct(StringComparer.Ordinal).Select(t => (object?)t).ToList();
                // SCRUM-1145: the items of the first list that are not in the second (== equality; null is an empty list): "the tokens that are not allowed"
                case "except":
                    if (args[0] is not (null or System.Collections.IList) || args[1] is not (null or System.Collections.IList)) throw new ExpressionException("type", $"except needs two lists, not {Kind(args[0])} and {Kind(args[1])}.");
                    var allowed = (args[1] as System.Collections.IList)?.Cast<object?>().ToList() ?? [];
                    return ((args[0] as System.Collections.IList)?.Cast<object?>() ?? []).Where(e => !allowed.Any(k => Equal(e, k))).ToList();
                case "jalaliYear" or "jalaliMonth" or "jalaliDay":
                    if (!TryDate(args[0], out var jd)) return null;
                    var cal = new PersianCalendar();
                    return c.Name == "jalaliYear" ? cal.GetYear(jd) : c.Name == "jalaliMonth" ? cal.GetMonth(jd) : (double)cal.GetDayOfMonth(jd);
                // SCRUM-1250 (wave 2, P10): pure and culture-invariant; nothing in gives nothing out unless said
                case "addWorkingDays":
                {
                    // every day counts but the weekly day off (the third argument, 'friday' when left out); the day itself is not counted
                    var off = args.Count > 2 && args[2] is not null ? Str(args[2], "addWorkingDays") : "friday";
                    if (!Enum.TryParse<DayOfWeek>(off, true, out var dayOff) || !Enum.IsDefined(dayOff) || off.Any(char.IsDigit)) throw new ExpressionException("type", $"addWorkingDays needs a day of the week as its day off, not '{off}'.");
                    if (!TryDate(args[0], out var from) || args[1] is not double count) return null;
                    if (count != Math.Floor(count) || count < 0 || count > 3660) throw new ExpressionException("type", "addWorkingDays takes a whole number of days from 0 to 3660.");
                    for (var added = 0; added < (int)count;) { from = from.AddDays(1); if (from.DayOfWeek != dayOff) added++; }
                    return Iso(from);
                }
                case "diffHours": return TryMoment(args[0], out var ma) && TryMoment(args[1], out var mb) ? (ma - mb).TotalHours : null;   // SCRUM-1373: as diffDays, with the time of day (a date = midnight)
                case "addHours":   // SCRUM-1250 (wave 3): the date-time (yyyy-MM-ddTHH:mm:ss, or a date = midnight) plus a number of hours (fractions allowed), as date-time text; empty when either is empty
                    return args[0] is string hs && hs.Length >= 10 && DateTime.TryParse(hs, CultureInfo.InvariantCulture, DateTimeStyles.None, out var hd) && args[1] is double hn
                        ? hd.AddHours(hn).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture) : null;
                case "localTime":   // SCRUM-1133: the date-time read as universal time, in the time of the server (the engine keeps the times of the flow history universal); empty when it is not a date-time
                    return args[0] is string us && us.Length > 10 && DateTime.TryParse(us, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var local)
                        ? local.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture) : null;
                case "now": return r.Ctx.Now.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
                case "replace":   // SCRUM-1350: every occurrence of the second text in the first becomes the third (ordinal, case counts); nothing in gives nothing out; an empty search text changes nothing
                {
                    if (args[0] is null) return null;
                    var inText = Str(args[0], "replace"); var find = Str(args[1], "replace");
                    return find.Length == 0 ? inText : inText.Replace(find, Str(args[2], "replace"), StringComparison.Ordinal);
                }
                case "left" or "right":
                {
                    if (args[0] is null) return null;
                    var cut = Str(args[0], c.Name); var take = (int)Math.Clamp(Math.Floor(Num(args[1], c.Name)), 0, cut.Length);
                    return c.Name == "left" ? cut[..take] : cut[^take..];
                }
                case "padLeft":
                {
                    if (args[0] is null) return null;
                    var width = Num(args[1], "padLeft");
                    var pad = args.Count > 2 ? Str(args[2], "padLeft") : " ";
                    if (width != Math.Floor(width) || width < 0 || width > 200 || pad.Length != 1) throw new ExpressionException("type", "padLeft takes a width from 0 to 200 and one character.");
                    return Str(args[0], "padLeft").PadLeft((int)width, pad[0]);
                }
                case "digits": return args[0] is null ? null : string.Concat(Str(args[0], "digits").Where(ch => ch is >= '0' and <= '9'));
                case "alphanumeric": return args[0] is null ? null : new string(Str(args[0], "alphanumeric").Where(char.IsLetterOrDigit).ToArray());   // SCRUM-1069: only the letters and digits (two codes compared without their separators)
                case "collapse": return args[0] is null ? null : string.Join(' ', Str(args[0], "collapse").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                // SCRUM-1080: fillTokens(text, 'Name', value, ...): each {{Name}} of the text (any case) as its value; a token without a value (null, or not named) stays as typed.
                // fillTokensHtml is the same for a rich text: the values are encoded, so what a user typed never becomes a tag
                case "fillTokens" or "fillTokensHtml":
                {
                    if (args[0] is null) return null;
                    if (args.Count % 2 == 0) throw new ExpressionException("arity", $"{c.Name} needs a text and then pairs of a name and a value.");
                    var fills = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    for (var i = 1; i < args.Count; i += 2) if (args[i + 1] is not null) fills[Str(args[i], c.Name)] = Str(args[i + 1], c.Name);
                    return TokenPattern.Replace(Str(args[0], c.Name), m => !fills.TryGetValue(m.Groups[1].Value, out var fill) ? m.Value
                        : c.Name == "fillTokens" ? fill : fill.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&#39;"));
                }
                case "plainText": return args[0] is null ? null : HtmlText(Str(args[0], "plainText"));   // SCRUM-1082: the words of a rich text, without its tags
                case "without":   // SCRUM-1385: the text without every part from a start mark to its end mark (a part inside a part belongs to it), each replaced by a space
                {
                    if (args[0] is null) return null;
                    var whole = Str(args[0], c.Name); var from = Str(args[1], c.Name); var to = Str(args[2], c.Name);
                    if (from.Length == 0 || to.Length == 0) return whole;
                    var kept = new System.Text.StringBuilder();
                    for (int i = 0, depth = 0; i < whole.Length;)
                    {
                        if (string.CompareOrdinal(whole, i, from, 0, from.Length) == 0) { if (depth++ == 0) kept.Append(' '); i += from.Length; }
                        else if (depth > 0 && string.CompareOrdinal(whole, i, to, 0, to.Length) == 0) { depth--; i += to.Length; }
                        else { if (depth == 0) kept.Append(whole[i]); i++; }
                    }
                    return kept.ToString();
                }
                case "before" or "after":
                {
                    // the text before, or after, the first separator; a text without it is all "before" and has no "after"
                    if (args[0] is null) return null;
                    var whole = Str(args[0], c.Name); var sep = Str(args[1], c.Name);
                    var at = sep.Length == 0 ? -1 : whole.IndexOf(sep, StringComparison.Ordinal);
                    return c.Name == "before" ? (at < 0 ? whole : whole[..at]) : (at < 0 ? "" : whole[(at + sep.Length)..]);
                }
                case "matches":
                {
                    // the whole text against the pattern (anchored); the plain pattern language the browser has too (\d and \w are ASCII), 100 ms at most
                    var pattern = Str(args[1], "matches");
                    if (pattern.Length is 0 or > 200) throw new ExpressionException("type", "matches takes a pattern of 1 to 200 characters.");
                    if (args[0] is null) return null;
                    try { return System.Text.RegularExpressions.Regex.IsMatch(Str(args[0], "matches"), "^(?:" + pattern + ")$", System.Text.RegularExpressions.RegexOptions.ECMAScript, TimeSpan.FromMilliseconds(100)); }
                    catch (System.Text.RegularExpressions.RegexMatchTimeoutException) { throw new ExpressionException("limit-steps", "The pattern of matches took too long."); }
                    catch (ArgumentException) { throw new ExpressionException("type", "The pattern of matches is not a valid pattern."); }
                }
                case "firstMatch":   // SCRUM-1349: the first part of the text that fits the pattern (the pattern language of matches, not anchored); none gives nothing
                {
                    var part = Str(args[1], "firstMatch");
                    if (part.Length is 0 or > 200) throw new ExpressionException("type", "firstMatch takes a pattern of 1 to 200 characters.");
                    if (args[0] is null) return null;
                    try { return System.Text.RegularExpressions.Regex.Match(Str(args[0], "firstMatch"), part, System.Text.RegularExpressions.RegexOptions.ECMAScript, TimeSpan.FromMilliseconds(100)) is { Success: true, Length: > 0 } hit ? hit.Value : null; }
                    catch (System.Text.RegularExpressions.RegexMatchTimeoutException) { throw new ExpressionException("limit-steps", "The pattern of firstMatch took too long."); }
                    catch (ArgumentException) { throw new ExpressionException("type", "The pattern of firstMatch is not a valid pattern."); }
                }
                case "isUrl": return args[0] is string url && url.Length > 0 && url == url.Trim() && Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.Host.Length > 0
                    && (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase));
                case "hasRole": return args[0] is string role && UserList(r, "roles").Contains(role, StringComparer.Ordinal);
                case "hasPermission": return args[0] is string permission && (r.Ctx.Permissions ?? UserList(r, "permissions")).Contains(permission, StringComparer.Ordinal);
            }
            throw new ExpressionException("unknown-function", $"\"{c.Name}\" is not a function.");
        }

        // SCRUM-1250 (wave 2, P10): a list of texts of the user root (user.roles, user.permissions); empty when the context has none
        private static IEnumerable<string> UserList(Run r, string name)
            => r.Ctx.Roots.GetValueOrDefault("user") is IReadOnlyDictionary<string, object?> user && user.GetValueOrDefault(name) is System.Collections.IList list ? list.OfType<string>() : [];
    }

    // SCRUM-1177 (B9): the database form of an expression, for a filter over a table ("OnHandQuantity - ReservedQuantity <= ReorderPoint"). It gives what Eval gives, part for part:
    // numbers are double? (a whole-number or decimal field is read as one, as ExpressionValues.Normalize reads it), null runs through + - * / and a minus, == and != are null-safe and
    // strict about kinds, an ordering with a null side is false, and null counts as false in and/or/not. Only the parts the database answers the same way are translated: literals,
    // fields, + - * /, a minus, == != < <= > >=, and/or/not, coalesce, abs, min and max. Anything else is "not-translatable": a list, an index, ?: and if, in, %, a division by anything
    // but a number other than zero, an ordering of texts (a database orders by its collation), a field that is not a number, a text, a yes/no or a date, the other functions, and a mix of
    // kinds whose answer would depend on a null (Eval would give a value for null and a "type" error otherwise).
    // SCRUM-1177 (B9, for B8's inspection priority): dates. A date field is its day (Eval reads a DateTime as "yyyy-MM-dd" text, so the time of day never counts), today() is the day of the
    // clock given to ToLinq (a constant of the query, the "now" Eval would be given), and addDays(date, n) adds a whole number of days. Dates compare (== != < <= > >=) with dates, and with a
    // text literal that is exactly a day ("2026-11-16"): Eval compares those as ISO texts, which orders them as days. Any other mix with a date stays not-translatable.
    internal static class Linq
    {
        private enum Kind { Null, Number, Text, YesNo, Date }

        private readonly record struct Part(Lx.Expression E, Kind Kind);

        private static readonly Part Nothing = new(Lx.Expression.Constant(null, typeof(object)), Kind.Null);

        public static Lx.Expression Translate(Node root, Func<string, Lx.Expression?> property, DateTime today) => Of(root, property, today.Date).E;

        private static ExpressionException No(string what) => new("not-translatable", $"{what} cannot be part of a database filter.");

        private static Part Of(Node n, Func<string, Lx.Expression?> property, DateTime today) => n switch
        {
            Literal { Value: null } => Nothing,
            Literal { Value: double d } => new(Lx.Expression.Constant(d, typeof(double?)), Kind.Number),
            Literal { Value: string s } => new(Lx.Expression.Constant(s, typeof(string)), Kind.Text),
            Literal { Value: bool b } => new(Lx.Expression.Constant(b, typeof(bool?)), Kind.YesNo),
            Ident or Member => Field(n, property),
            Unary u => OfUnary(u.Op, Of(u.Operand, property, today)),
            Binary b => OfBinary(b.Op, Of(b.Left, property, today), Of(b.Right, property, today)),
            Call c => OfCall(c.Name, c.Args.Select(a => Of(a, property, today)).ToList(), today),
            Index => throw No("An index ([...])"),
            ArrayLit => throw No("A list"),
            Ternary => throw No("A choice (?:)"),
            _ => throw No("This part"),
        };

        // a name (or a dotted name) is the field the caller gives for it, read as a number (double?), a text or a yes/no (bool?)
        private static Part Field(Node n, Func<string, Lx.Expression?> property)
        {
            var path = Path(n) ?? throw No("A field of an index or a call");
            var e = property(path) ?? throw No($"\"{path}\"");
            var type = Nullable.GetUnderlyingType(e.Type) ?? e.Type;
            if (type == typeof(string)) return new(e, Kind.Text);
            if (type == typeof(bool)) return new(e.Type == typeof(bool?) ? e : Lx.Expression.Convert(e, typeof(bool?)), Kind.YesNo);
            if (type == typeof(double)) return new(e.Type == typeof(double?) ? e : Lx.Expression.Convert(e, typeof(double?)), Kind.Number);
            if (type == typeof(int) || type == typeof(long) || type == typeof(short) || type == typeof(byte) || type == typeof(float) || type == typeof(decimal))
                return new(Lx.Expression.Convert(e.Type == type ? Lx.Expression.Convert(e, typeof(double)) : e, typeof(double?)), Kind.Number);
            if (type == typeof(DateTime))   // SCRUM-1177: its day, as Eval reads it ("yyyy-MM-dd")
                return new(e.Type == type
                    ? Lx.Expression.Convert(Lx.Expression.Property(e, nameof(DateTime.Date)), typeof(DateTime?))
                    // HasValue, not "== null": EF Core removes a null check written as "x == null ? null : x...", and the day of an empty date then throws where the query runs in memory
                    : Lx.Expression.Condition(Lx.Expression.Property(e, nameof(Nullable<DateTime>.HasValue)),
                        Lx.Expression.Convert(Lx.Expression.Property(Lx.Expression.Property(e, nameof(Nullable<DateTime>.Value)), nameof(DateTime.Date)), typeof(DateTime?)), Lx.Expression.Constant(null, typeof(DateTime?))), Kind.Date);
            throw No($"\"{path}\" ({type.Name})");
        }

        private static string? Path(Node n) => n switch
        {
            Ident i => i.Name,
            Member m when Path(m.Target) is { } target => target + "." + m.Name,
            _ => null,
        };

        private static Part OfUnary(string op, Part a) => (op, a.Kind) switch
        {
            ("neg", Kind.Null) => Nothing,
            ("neg", Kind.Number) when a.E is Lx.ConstantExpression { Value: double d } => new(Lx.Expression.Constant(-d, typeof(double?)), Kind.Number),
            ("neg", Kind.Number) => new(Lx.Expression.Negate(a.E), Kind.Number),
            ("not", Kind.Null or Kind.YesNo) => YesNo(Lx.Expression.Not(Truth(a))),
            _ => throw No(op == "not" ? "\"not\" of a number or a text" : "A minus of a text or a yes/no"),
        };

        private static Part OfBinary(string op, Part l, Part r)
        {
            switch (op)
            {
                case "and" or "or":
                    if (l.Kind is Kind.Number or Kind.Text or Kind.Date || r.Kind is Kind.Number or Kind.Text or Kind.Date) throw No($"\"{op}\" of a number, a text or a date");
                    return YesNo(op == "and" ? Lx.Expression.AndAlso(Truth(l), Truth(r)) : Lx.Expression.OrElse(Truth(l), Truth(r)));
                case "==" or "!=":
                    (l, r) = DayLiterals(l, r);
                    if ((l.Kind == Kind.Date && r.Kind == Kind.Text) || (r.Kind == Kind.Date && l.Kind == Kind.Text)) throw No($"\"{op}\" of a date and a text other than a day (\"yyyy-MM-dd\")");
                    return YesNo(op == "==" ? Same(l, r) : Lx.Expression.Not(Same(l, r)));
                case "<" or "<=" or ">" or ">=":
                    if (l.Kind == Kind.Null || r.Kind == Kind.Null) return YesNo(Lx.Expression.Constant(false));
                    (l, r) = DayLiterals(l, r);
                    if (!(l.Kind == r.Kind && l.Kind is Kind.Number or Kind.Date)) throw No("An ordering of anything but two numbers or two dates");
                    var order = op switch
                    {
                        "<" => Lx.Expression.LessThan(l.E, r.E),
                        "<=" => Lx.Expression.LessThanOrEqual(l.E, r.E),
                        ">" => Lx.Expression.GreaterThan(l.E, r.E),
                        _ => Lx.Expression.GreaterThanOrEqual(l.E, r.E),
                    };
                    // false when a side is null, written out so that a "not" around it keeps that answer in the database too
                    return YesNo(Lx.Expression.AndAlso(HasValue(l), Lx.Expression.AndAlso(HasValue(r), order)));
                case "+" or "-" or "*" or "/":
                    if (l.Kind == Kind.Null || r.Kind == Kind.Null) return Nothing;
                    if (op == "+" && l.Kind == Kind.Text && r.Kind == Kind.Text)
                        return new(Lx.Expression.Condition(Lx.Expression.OrElse(IsNull(l), IsNull(r)), Lx.Expression.Constant(null, typeof(string)),
                            Lx.Expression.Call(typeof(string).GetMethod(nameof(string.Concat), [typeof(string), typeof(string)])!, l.E, r.E)), Kind.Text);
                    if (l.Kind != Kind.Number || r.Kind != Kind.Number) throw No($"\"{op}\" of anything but two numbers (or two texts for +)");
                    if (op == "/" && !(r.E is Lx.ConstantExpression { Value: double divisor } && divisor != 0)) throw No("A division by anything but a number other than zero");
                    return new(op switch
                    {
                        "+" => Lx.Expression.Add(l.E, r.E),
                        "-" => Lx.Expression.Subtract(l.E, r.E),
                        "*" => Lx.Expression.Multiply(l.E, r.E),
                        _ => Lx.Expression.Divide(l.E, r.E),
                    }, Kind.Number);
                default: throw No($"\"{op}\"");   // in, %
            }
        }

        private static Part OfCall(string name, List<Part> args, DateTime today)
        {
            var given = args.Where(a => a.Kind != Kind.Null).ToList();   // a null literal is never the answer of coalesce, min or max
            switch (name)
            {
                case "coalesce":
                    if (given.Count == 0) return Nothing;
                    if (given.Any(a => a.Kind != given[0].Kind)) throw No("coalesce of values of different kinds");
                    return new(given.Take(given.Count - 1).Reverse().Aggregate(given[^1].E, (rest, a) => Lx.Expression.Coalesce(a.E, rest)), given[0].Kind);
                case "abs":
                    if (args[0].Kind == Kind.Null) return Nothing;
                    if (args[0].Kind != Kind.Number) throw No("abs of anything but a number");
                    return new(Lx.Expression.Condition(IsNull(args[0]), Lx.Expression.Constant(null, typeof(double?)),
                        Lx.Expression.Convert(Lx.Expression.Call(typeof(Math).GetMethod(nameof(Math.Abs), [typeof(double)])!, Lx.Expression.Property(args[0].E, nameof(Nullable<double>.Value))), typeof(double?))), Kind.Number);
                case "min" or "max":
                    if (given.Count == 0) return Nothing;
                    if (given.Any(a => a.Kind != Kind.Number)) throw No($"{name} of anything but numbers");
                    if (given.Count > 4) throw No($"{name} of more than 4 values");   // each value is repeated in the comparisons that follow it
                    return new(given.Skip(1).Aggregate(given[0].E, (best, a) => Pick(best, a.E, name == "min")), Kind.Number);
                case "today": return Day(today);   // SCRUM-1177: the clock of the query, as Eval's ctx.Now
                case "addDays":
                    // Eval: a date (the first 10 characters of a text) plus n days, null when the first is no date or n no number; here only a whole number of days (a database adds whole days)
                    var start = args[0].Kind == Kind.Text && args[0].E is Lx.ConstantExpression { Value: string st } ? (TryDay(st, prefix: true, out var sd) ? Day(sd) : Nothing) : args[0];
                    if (start.Kind == Kind.Null || args[1].Kind == Kind.Null) return Nothing;
                    if (start.Kind != Kind.Date) throw No("addDays of anything but a date");
                    if (args[1].E is not Lx.ConstantExpression { Value: double n } || n != Math.Floor(n) || Math.Abs(n) > 100000) throw No("addDays of anything but a whole number of days");
                    if (start.E is Lx.ConstantExpression { Value: DateTime cd }) return Day(cd.AddDays(n));
                    return new(Lx.Expression.Condition(IsNull(start), Lx.Expression.Constant(null, typeof(DateTime?)),
                        Lx.Expression.Convert(Lx.Expression.Call(Lx.Expression.Property(start.E, nameof(Nullable<DateTime>.Value)), typeof(DateTime).GetMethod(nameof(DateTime.AddDays), [typeof(double)])!,
                            Lx.Expression.Constant(n)), typeof(DateTime?))), Kind.Date);
                default: throw No($"The function {name}");
            }
        }

        // SCRUM-1177: a day as a constant of the query
        private static Part Day(DateTime d) => new(Lx.Expression.Constant(d.Date, typeof(DateTime?)), Kind.Date);

        // Eval's TryDate: "yyyy-MM-dd", for addDays the first 10 characters of a longer text; a comparison takes a literal that is exactly a day
        private static bool TryDay(string s, bool prefix, out DateTime d)
        {
            d = default;
            if (s.Length < 10 || (!prefix && s.Length != 10)) return false;
            return DateTime.TryParseExact(s[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d);
        }

        // SCRUM-1177: next to a date, a text literal that is exactly a day is that day (Eval compares both as ISO texts, which order and match as days)
        private static (Part, Part) DayLiterals(Part l, Part r)
        {
            static Part AsDay(Part p) => p.Kind == Kind.Text && p.E is Lx.ConstantExpression { Value: string s } && TryDay(s, prefix: false, out var d) ? Day(d) : p;
            if (l.Kind == Kind.Date) r = AsDay(r);
            if (r.Kind == Kind.Date) l = AsDay(l);
            return (l, r);
        }

        // the smaller (or larger) of two numbers; a null one is passed over, as Eval passes over nulls
        private static Lx.Expression Pick(Lx.Expression a, Lx.Expression b, bool min)
        {
            var none = Lx.Expression.Constant(null, typeof(double?));
            return Lx.Expression.Condition(Lx.Expression.Equal(a, none), b,
                Lx.Expression.Condition(Lx.Expression.Equal(b, none), a,
                    Lx.Expression.Condition(min ? Lx.Expression.LessThanOrEqual(a, b) : Lx.Expression.GreaterThanOrEqual(a, b), a, b)));
        }

        // == as Eval.Equal: null equals null only, and values of two kinds are never equal (so only when both are null)
        private static Lx.Expression Same(Part l, Part r)
        {
            if (l.Kind == Kind.Null && r.Kind == Kind.Null) return Lx.Expression.Constant(true);
            if (l.Kind == Kind.Null) return IsNull(r);
            if (r.Kind == Kind.Null) return IsNull(l);
            if (l.Kind != r.Kind) return Lx.Expression.AndAlso(IsNull(l), IsNull(r));
            return Lx.Expression.Equal(l.E, r.E);
        }

        // a condition as Eval.Truth reads it: true is true, null and false are false
        private static Lx.Expression Truth(Part a) => a.Kind == Kind.Null ? Lx.Expression.Constant(false) : Lx.Expression.Equal(a.E, Lx.Expression.Constant(true, typeof(bool?)));

        private static Part YesNo(Lx.Expression test) => new(Lx.Expression.Convert(test, typeof(bool?)), Kind.YesNo);

        private static Lx.Expression IsNull(Part a) => Lx.Expression.Equal(a.E, Lx.Expression.Constant(null, a.E.Type));

        private static Lx.Expression HasValue(Part a) => Lx.Expression.NotEqual(a.E, Lx.Expression.Constant(null, a.E.Type));
    }
}

/// <summary>A checked expression, ready to run against a context any number of times.</summary>
public sealed partial class CompiledExpression
{
    private readonly ExpressionCompiler.Node _root;
    private readonly ExpressionLimits _limits;

    internal CompiledExpression(string source, ExpressionCompiler.Node root, IReadOnlyCollection<string> roots, ExpressionLimits limits)
    {
        Source = source; _root = root; Roots = roots; _limits = limits;
    }

    public string Source { get; }
    /// <summary>The variable names the expression reads (the first part of <c>values.status</c> is <c>values</c>); used for the references of a definition.</summary>
    public IReadOnlyCollection<string> Roots { get; }
    /// <summary>SCRUM-1250 (wave 2, P10): the permission names the expression asks with <c>hasPermission('X.Y')</c>, so a caller resolves them once and gives them in <see cref="ExpressionContext.Permissions"/>.</summary>
    public IReadOnlyCollection<string> Permissions { get; init; } = [];

    /// <summary>
    /// SCRUM-1066: the names the expression reads directly under <paramref name="root"/> (<c>row.total</c> and <c>row['total']</c> read total), so columns that read each other can be worked out in
    /// the right order. <paramref name="whole"/>: the root is also read alone or by a name only the run knows (<c>row[posted.x]</c>), so the names do not say everything.
    /// </summary>
    public IReadOnlyCollection<string> Reads(string root, out bool whole)
    {
        var names = new SortedSet<string>(StringComparer.Ordinal);
        whole = ExpressionCompiler.Named(_root, root, names);
        return names;
    }

    /// <summary>Runs the expression. Whole numbers come back as <see cref="double"/>; lists as <see cref="List{T}"/>; an expression that breaks a rule or a limit throws <see cref="ExpressionException"/>.</summary>
    public object? Evaluate(ExpressionContext context)
        => ExpressionCompiler.Eval.Eval1(_root, new ExpressionCompiler.Eval.Run(context, _limits));

    /// <summary>
    /// SCRUM-1177: the expression as a LINQ expression a database can run, for a filter over a table. <paramref name="property"/> gives the field a name stands for (<c>"OnHandQuantity"</c>,
    /// or <c>"values.amount"</c> for a dotted name), or null when there is none. The result is a <see cref="Nullable{Double}"/> (a number), a <see cref="string"/>, a
    /// <see cref="Nullable{Boolean}"/> (a condition; null counts as false) or a null constant, and it gives what <see cref="Evaluate"/> gives over the same values. A part without such a form
    /// throws <see cref="ExpressionException"/> with the code <c>not-translatable</c>; call it when the definition is checked, so the error comes before any request does.
    /// SCRUM-1177: a date field gives a <see cref="Nullable{DateTime}"/> (its day); <c>today()</c> is the day of <see cref="DateTime.Today"/>, a constant of the query built now.
    /// </summary>
    public Lx.Expression ToLinq(Func<string, Lx.Expression?> property) => ToLinq(property, DateTime.Today);

    /// <summary>SCRUM-1177: <c>ToLinq(property)</c> with the clock of <c>today()</c> given, the <c>now</c> an <see cref="ExpressionContext"/> of the same request would have.</summary>
    public Lx.Expression ToLinq(Func<string, Lx.Expression?> property, DateTime today) => ExpressionCompiler.Linq.Translate(_root, property, today);

    /// <summary>
    /// SCRUM-1250 (G6): the expression as T-SQL over the columns of a row, for a read that filters in the database. A name <c>row['field']</c> or <c>row.field</c> is the column <paramref name="column"/> gives
    /// (the SQL of the column and whether it is a yes/no column), or null when there is none. <c>IsCondition</c> says the text is a predicate (true or false) and not a value. The subset: literals,
    /// null, the row's columns, not, minus, and, or, ==, !=, the four comparisons, + - * /, ?:, if, coalesce, today, now, isEmpty, len, lower, upper, abs, year, month, day, addDays. Anything else throws
    /// <see cref="ExpressionException"/> with the code <c>not-translatable</c> (call it when the definition is checked). <paramref name="now"/> is the clock of <c>today()</c> and <c>now()</c>.
    /// </summary>
    public (string Sql, bool IsCondition) ToSql(Func<string, (string Sql, bool IsBool)?> column, DateTime now)
    {
        var part = ExpressionCompiler.Sql.Of(_root, column, now);
        return (part.Sql, part.Cond);
    }

    /// <summary>For conditions (visible, required, readonly): true, false or nothing (= false); any other result is an error.</summary>
    public bool EvaluateCondition(ExpressionContext context)
    {
        var v = Evaluate(context);
        if (v is null) return false;
        if (v is bool b) return b;
        throw new ExpressionException("type", "A condition must give true or false.");
    }
}
