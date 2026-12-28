namespace PEMS.Application.Expressions;

public static partial class ExpressionCompiler
{
    internal static class Eval
    {
        public sealed class Run(ExpressionContext ctx, ExpressionLimits limits)
        {
            public ExpressionContext Ctx { get; } = ctx;
            public ExpressionLimits Limits { get; } = limits;
            public int Steps;
            public void Step() { if (++Steps > Limits.MaxSteps) throw new ExpressionException("limit-steps",
                $"The expression needed more than {Limits.MaxSteps} steps."); }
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
                case Call { Name: "if" } c: return Truth(Eval1(c.Args[0], r), "condition") ? Eval1(c.Args[1], r) : Eval1(c.Args[2], r);
                case Call { Name: "coalesce" } c:   // no value is worked out after the first one that is there
                    foreach (var arg in c.Args) if (Eval1(arg, r) is { } given) return given;
                    return null;
                case Call c: return Functions.All[c.Name].Run(new FunctionArgs(c.Name, c.Args.Select(a => Eval1(a, r)).ToList(), r));
            }
            throw new ExpressionException("syntax", "Unknown expression part.");
        }

        private static bool Truth(object? v, string what)
        {
            if (v is null) return false;
            if (v is bool b) return b;
            throw new ExpressionException("type", $"A {what} must be true or false, not {Kind(v)}.");
        }

        public static string Kind(object? v)
            => v switch { null => "nothing", bool => "a boolean", double => "a number", string => "a text", System.Collections.IList => "a list",
            _ => "an object" };

        private static object? Get(object? target, string name)
            => target is IReadOnlyDictionary<string, object?> d && d.TryGetValue(name, out var v) ? v
             : target is System.Collections.IList l && name == "length" ? (double)l.Count
             : target is string s && name == "length" ? (double)s.Length : null;

        private static object? GetAt(object? target, object? at)
        {
            if (target is System.Collections.IList list && at is double d) { var i = (int)d; return d == i && i >= 0 && i < list.Count ? list[i] : null; }
            return target is IReadOnlyDictionary<string, object?> m && at is string k ? m.GetValueOrDefault(k) : null;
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
            if (b.Op == "and") return Truth(Eval1(b.Left, r), "condition") && Truth(Eval1(b.Right, r), "condition");
            if (b.Op == "or") return Truth(Eval1(b.Left, r), "condition") || Truth(Eval1(b.Right, r), "condition");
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
    }
}
