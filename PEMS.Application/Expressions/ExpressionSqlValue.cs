using System.Collections;
using System.Globalization;

namespace PEMS.Application.Expressions;

/// <summary>What a SQL value of <see cref="CompiledExpression.ToSqlValue"/> is: nothing (NULL), a text (a date is its text yyyy-MM-ddTHH:mm:ss, as a row shows
/// it), a number, a number without a fraction, or yes/no.</summary>
public enum SqlKind { Nothing, Text, Number, Whole, YesNo }

public sealed partial class CompiledExpression
{
    /// <summary>
    /// the expression as a T-SQL value with what <see cref="Evaluate"/> gives over the same row, so a list can be filtered and ordered by it in the database.
    /// <paramref name="column"/> gives the SQL and the kind of a name of <c>row</c>, or null when there is none; every part that does not read the row is
    /// worked out with <paramref name="context"/> and stands as a constant. Values of two kinds are never mixed. A part without such a form throws
    /// <see cref="ExpressionException"/> with the code <c>not-translatable</c>; the caller then works the column out row by row. The one
    /// difference: a division by zero is nothing here, also inside a coalesce.
    /// </summary>
    public (string Sql, SqlKind Kind) ToSqlValue(Func<string, (string Sql, SqlKind Kind)?> column, ExpressionContext context)
    {
        var part = new ExpressionCompiler.SqlValue(column, new ExpressionCompiler.Eval.Run(context, _limits)).Of(_root);
        return part.Sql.Length <= ExpressionCompiler.SqlValue.Longest ? (part.Sql, part.Kind)
            : throw new ExpressionException("not-translatable", "The expression is too long for a database value.");
    }
}

public static partial class ExpressionCompiler
{
    internal sealed class SqlValue(Func<string, (string Sql, SqlKind Kind)?> column, Eval.Run run)
    {
        public const int Longest = 20000;
        private const string Ordinal = " COLLATE Latin1_General_BIN2";   // case counts, as in Evaluate

        /// <summary>A value: numbers are float, yes/no is 1 or 0; <paramref name="Fixed"/>: a constant that is not NULL.</summary>
        internal readonly record struct Part(string Sql, SqlKind Kind, bool Fixed = false)
        {
            public bool IsNumber => Kind is SqlKind.Number or SqlKind.Whole;
        }

        private static readonly Part Null = new("NULL", SqlKind.Nothing);

        private static ExpressionException No(string what) => new("not-translatable", $"{what} has no database value.");
        private static Part Flag(string condition) => new($"(CASE WHEN {condition} THEN 1 ELSE 0 END)", SqlKind.YesNo);
        private static Part Whole(string sql) => new($"CAST({sql} AS float)", SqlKind.Whole);

        public Part Of(Node n)
        {
            if (!ReadsRow(n)) return Constant(Eval.Eval1(n, run));
            switch (n)
            {
                case Index { Target: Ident { Name: "row" }, At: Literal { Value: string name } }: return Column(name);
                case Member { Target: Ident { Name: "row" } } m: return Column(m.Name);
                case Unary { Op: "not" } u: return new($"(CASE WHEN {Is(Of(u.Operand))} THEN 0 ELSE 1 END)", SqlKind.YesNo);
                case Unary { Op: "neg" } u: return Number(Of(u.Operand)) is { Kind: not SqlKind.Nothing } x ? x with { Sql = $"(-{x.Sql})" } : Null;
                case Ternary t: return Choose(Of(t.Test), Of(t.Then), Of(t.Else));
                case Binary b: return OfBinary(b);
                case Call c: return OfCall(c);
            }
            throw No("This part");
        }

        private static bool ReadsRow(Node n)
        {
            var names = new SortedSet<string>(StringComparer.Ordinal);
            return Named(n, "row", names) || names.Count > 0;
        }

        private Part Column(string name) => column(name) is { } c ? new Part(c.Sql, c.Kind) : throw No($"\"{name}\"");

        private static Part Constant(object? value) => value switch
        {
            null => Null,
            bool b => new(b ? "1" : "0", SqlKind.YesNo, true),
            double d when double.IsFinite(d)
                => new($"CAST({d.ToString("R", CultureInfo.InvariantCulture)} AS float)", d == Math.Floor(d) && Math.Abs(d) < 1e15 ? SqlKind.Whole
                : SqlKind.Number, true),
            string s => new("N'" + s.Replace("'", "''", StringComparison.Ordinal) + "'", SqlKind.Text, true),
            _ => throw No("A list"),
        };

        // a condition as Evaluate reads it: nothing is false
        private static string Is(Part p)
            => p.Kind switch { SqlKind.Nothing => "1 = 0", SqlKind.YesNo => $"{p.Sql} = 1", _ => throw No("A value where a condition is needed") };

        private static Part Number(Part p) => p.IsNumber || p.Kind == SqlKind.Nothing ? p : throw No("A number that is a text or yes/no");
        private static Part Text(Part p) => p.Kind is SqlKind.Text or SqlKind.Nothing ? p : throw No("A text that is a number or yes/no");

        // the one kind of values of which one is given; nothing goes with every kind
        private static SqlKind Common(IEnumerable<Part> parts)
        {
            var kinds = parts.Select(p => p.Kind).Where(k => k != SqlKind.Nothing).Distinct().ToList();
            return kinds.Count == 0 ? SqlKind.Nothing : kinds.Count == 1 ? kinds[0] : kinds.All(k => k is SqlKind.Number or SqlKind.Whole) ? SqlKind.Number
                : throw No("A value of two kinds");
        }

        private static Part Choose(Part test, Part then, Part otherwise)
            => Common([then, otherwise]) is var kind and not SqlKind.Nothing ? new($"(CASE WHEN {Is(test)} THEN {then.Sql} ELSE {otherwise.Sql} END)", kind)
                : Null;

        private Part OfBinary(Binary b)
        {
            if (b.Op == "in") return In(Of(b.Left), b.Right);
            var l = Of(b.Left); var r = Of(b.Right);
            switch (b.Op)
            {
                case "and" or "or": return Flag($"{Is(l)} {b.Op.ToUpperInvariant()} {Is(r)}");
                case "==": return Flag(Same(l, r));
                case "!=": return Flag($"NOT ({Same(l, r)})");
                case "<" or "<=" or ">" or ">=":
                    if (l.Kind == SqlKind.Nothing || r.Kind == SqlKind.Nothing) return Constant(false);
                    return Common([l, r]) == SqlKind.YesNo ? throw No("An order of yes and no")
                        : Flag($"{l.Sql} {b.Op} {r.Sql}{(l.Kind == SqlKind.Text ? Ordinal : "")}");
            }
            if (l.Kind == SqlKind.Nothing || r.Kind == SqlKind.Nothing) return Null;
            var whole = l.Kind == SqlKind.Whole && r.Kind == SqlKind.Whole;
            return b.Op switch
            {
                "+" when l.Kind == SqlKind.Text && r.Kind == SqlKind.Text => new($"({l.Sql} + {r.Sql})", SqlKind.Text),
                "+" or "-" or "*" => new($"({Number(l).Sql} {b.Op} {Number(r).Sql})", whole ? SqlKind.Whole : SqlKind.Number),
                "/" => new($"({Number(l).Sql} / NULLIF({Number(r).Sql}, 0))", SqlKind.Number),
                _ => throw No($"The operator {b.Op}"),
            };
        }

        // equal values, or both nothing; values of two kinds are equal only when both are nothing. True or false for every row once it stands in a CASE.
        private static string Same(Part l, Part r)
        {
            if (l.Kind == SqlKind.Nothing && r.Kind == SqlKind.Nothing) return "1 = 1";
            if (l.Kind == SqlKind.Nothing) return $"{r.Sql} IS NULL";
            if (r.Kind == SqlKind.Nothing) return $"{l.Sql} IS NULL";
            var neither = $"({l.Sql} IS NULL AND {r.Sql} IS NULL)";
            if (l.Kind != r.Kind && !(l.IsNumber && r.IsNumber)) return neither;
            var equal = $"(CASE WHEN {l.Sql} = {r.Sql}{(l.Kind == SqlKind.Text ? Ordinal : "")} THEN 1 ELSE 0 END) = 1";
            return l.Fixed || r.Fixed ? equal : $"({equal} OR {neither})";
        }

        private Part In(Part left, Node list)
        {
            var items = list is ArrayLit a ? a.Items.Select(Of) : !ReadsRow(list) && Eval.Eval1(list, run) is IList values
                ? values.Cast<object?>().Select(Constant) : throw No("A list that is read from the row");
            return Flag(string.Join(" OR ", items.Select(i => Same(left, i)).DefaultIfEmpty("1 = 0")));
        }

        private Part OfCall(Call c)
        {
            if (c.Name == "if") return Choose(Of(c.Args[0]), Of(c.Args[1]), Of(c.Args[2]));
            var a = c.Args.Select(Of).ToList();
            string Day(int i) => $"TRY_CONVERT(date, LEFT({Text(a[i]).Sql}, 10), 23)";
            switch (c.Name)
            {
                case "coalesce":
                    var given = a.Where(p => p.Kind != SqlKind.Nothing).ToList();
                    return given.Count < 2 ? given.Append(Null).First() : new($"COALESCE({string.Join(", ", given.Select(p => p.Sql))})", Common(given));
                case "isEmpty": return a[0].Kind == SqlKind.Text ? Flag($"LTRIM(RTRIM(COALESCE({a[0].Sql}, N''))) = N''") : Flag(Same(a[0], Null));
                case "text": return AsText(a[0]);
                case "len": return Whole($"COALESCE(LEN({Text(a[0]).Sql} + N'|') - 1, 0)");
                case "contains" when a[1] is { Kind: SqlKind.Text, Fixed: true,
                    Sql.Length: > 3 }: return Flag($"CHARINDEX({a[1].Sql}{Ordinal}, {Text(a[0]).Sql}) > 0");
                case "startsWith" when a[1] is { Kind: SqlKind.Text, Fixed: true,
                    Sql.Length: > 3 }: return Flag($"CHARINDEX({a[1].Sql}{Ordinal}, {Text(a[0]).Sql}) = 1");
                case "min" or "max": return Bound(c.Name, a.Where(p => p.Kind != SqlKind.Nothing).ToList());
            }
            if (a[0].Kind == SqlKind.Nothing) return Null;   // every function below gives nothing for nothing
            switch (c.Name)
            {
                case "lower" or "upper": return new($"{c.Name.ToUpperInvariant()}({Text(a[0]).Sql})", SqlKind.Text);
                case "trim": return new($"LTRIM(RTRIM({Text(a[0]).Sql}))", SqlKind.Text);
                case "left" when a[1] is { Kind: SqlKind.Whole, Fixed: true }
                    && !a[1].Sql.Contains('-'): return new($"LEFT({Text(a[0]).Sql}, CAST({a[1].Sql} AS int))", SqlKind.Text);
                case "abs": return new($"ABS({Number(a[0]).Sql})", a[0].Kind);
                case "round" when a.Count == 1
                    || a[1] is { Kind: SqlKind.Whole,
                    Fixed: true }: return new($"ROUND({Number(a[0]).Sql}, {(a.Count == 1 ? "0" : $"CAST({a[1].Sql} AS int)")})", a.Count == 1 ? SqlKind.Whole
                    : a[0].Kind);
                case "number": return Number(a[0]);
                case "diffDays": return Whole($"DATEDIFF(day, {Day(1)}, {Day(0)})");
                case "addDays" when a[1].Kind == SqlKind.Whole: return new($"CONVERT(nvarchar(10), DATEADD(day, CAST({a[1].Sql} AS int), {Day(0)}), 23)",
                    SqlKind.Text);
                case "year" or "month" or "day": return Whole($"{c.Name.ToUpperInvariant()}({Day(0)})");
            }
            throw No($"The function {c.Name}");
        }

        private static Part AsText(Part p) => p.Kind switch
        {
            SqlKind.Nothing => Constant(""),
            SqlKind.Text => p.Fixed ? p : new($"COALESCE({p.Sql}, N'')", SqlKind.Text),
            SqlKind.Whole => new($"COALESCE(CONVERT(nvarchar(20), CAST({p.Sql} AS bigint)), N'')", SqlKind.Text),
            SqlKind.YesNo => new($"(CASE {p.Sql} WHEN 1 THEN N'true' WHEN 0 THEN N'false' ELSE N'' END)", SqlKind.Text),
            _ => throw No("The text of a number with a fraction"),
        };

        private static Part Bound(string function, List<Part> parts)
        {
            var kind = Common(parts);
            if (kind == SqlKind.Nothing) return Null;
            if (kind == SqlKind.YesNo) throw No("The largest of yes and no");
            return new($"(SELECT {function.ToUpperInvariant()}(m.[v]{(kind == SqlKind.Text ? Ordinal : "")}) FROM (VALUES "
                + $"{string.Join(", ", parts.Select(p => $"({p.Sql})"))}) m([v]))", kind);
        }
    }
}
