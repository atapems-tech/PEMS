using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Lx = System.Linq.Expressions;

namespace PEMS.Application.Expressions;

// SCRUM-39 (#15), ADR-0015: the expression language of the definitions (visible, required, readonly, validation conditions, computed values).
// A small language with no statements, no loops, no assignment and no calls into .NET: only the functions of ExpressionFunctions.cs. The same grammar and semantics are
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
    /// <summary>SCRUM-1417: the text of the expression that failed when it ran, for the log.</summary>
    public string? Expression { get; internal set; }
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
    public static object? FromJson(JsonNode? node) => node switch
    {
        null => null,
        JsonObject o => o.ToDictionary(p => p.Key, p => FromJson(p.Value), StringComparer.Ordinal),
        JsonArray a => a.Select(FromJson).ToList(),
        JsonValue v => v.GetValueKind() switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => v.GetValue<double>(),
            JsonValueKind.String => v.GetValue<string>(),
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
        JsonNode n => FromJson(n),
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
        var permissions = new SortedSet<string>(StringComparer.Ordinal);
        Asked(root, roots, permissions);
        if (allowedRoots is not null)
            foreach (var r in roots)
                if (!allowedRoots.Contains(r)) throw new ExpressionException("unknown-variable", $"\"{r}\" is not a variable here (available: {string.Join(", ", allowedRoots.OrderBy(x => x, StringComparer.Ordinal))}).");
        return new CompiledExpression(source, root, roots, limits) { Permissions = permissions };
    }

    // the variable names an expression reads, and (SCRUM-1250, wave 2, P10) the permission names hasPermission('X.Y') asks (a literal, checked by the parser)
    private static void Asked(Node n, SortedSet<string> roots, SortedSet<string> permissions)
    {
        if (n is Ident i) roots.Add(i.Name);
        if (n is Call { Name: "hasPermission" } c && c.Args[0] is Literal { Value: string name }) permissions.Add(name);
        foreach (var part in Parts(n)) Asked(part, roots, permissions);
    }

    public static bool TryCompile(string source, out CompiledExpression? compiled, out ExpressionException? error, IReadOnlyCollection<string>? allowedRoots = null, ExpressionLimits? limits = null)
    {
        try { compiled = Compile(source, allowedRoots, limits); error = null; return true; }
        catch (ExpressionException ex) { compiled = null; error = ex; return false; }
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
}

/// <summary>A checked expression, ready to run against a context any number of times.</summary>
public sealed partial class CompiledExpression
{
    private readonly ExpressionCompiler.Node _root;
    internal ExpressionCompiler.Node Root => _root;   // SCRUM-1419: ConditionRows reads a condition as rows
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
    {
        try { return ExpressionCompiler.Eval.Eval1(_root, new ExpressionCompiler.Eval.Run(context, _limits)); }
        catch (ExpressionException e) { e.Expression = Source; throw; }
    }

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
        throw new ExpressionException("type", "A condition must give true or false.") { Expression = Source };
    }
}
