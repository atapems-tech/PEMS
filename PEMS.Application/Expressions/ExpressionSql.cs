using System.Globalization;

namespace PEMS.Application.Expressions;

public static partial class ExpressionCompiler
{
    /// <summary>The translation of an expression into T-SQL (see <see cref="CompiledExpression.ToSql"/>).</summary>
    internal static class Sql
    {
        internal readonly record struct Part(string Sql, bool Cond);

        private static ExpressionException No(string what) => new("not-translatable", $"{what} cannot be part of a database condition.");
        private static string Text(string s) => "N'" + s.Replace("'", "''", StringComparison.Ordinal) + "'";
        private static Part V(string sql) => new(sql, false);
        private static Part C(string sql) => new(sql, true);
        private static string Value(Part p) => p.Cond ? $"(CASE WHEN {p.Sql} THEN 1 ELSE 0 END)" : p.Sql;
        private static string Cond(Part p) => p.Cond ? p.Sql : throw No("A value where a condition is needed");

        public static Part Of(Node n, Func<string, (string Sql, bool IsBool)?> column, DateTime now)
        {
            Part Sub(Node x) => Of(x, column, now);
            switch (n)
            {
                case Literal { Value: null }: return V("NULL");
                case Literal { Value: bool b }: return C(b ? "1 = 1" : "1 = 0");
                case Literal { Value: double d }: return V(d.ToString("R", CultureInfo.InvariantCulture));
                case Literal { Value: string s }: return V(Text(s));
                case Index { Target: Ident { Name: "row" }, At: Literal { Value: string name } }: return Row(name, column);
                case Member { Target: Ident { Name: "row" } } m: return Row(m.Name, column);
                case Unary { Op: "not" } u: return C($"NOT ({Cond(Sub(u.Operand))})");
                case Unary { Op: "neg" } u: return V($"(-{Value(Sub(u.Operand))})");
                case Ternary t: return V($"(CASE WHEN {Cond(Sub(t.Test))} THEN {Value(Sub(t.Then))} ELSE {Value(Sub(t.Else))} END)");
                case Binary b: return OfBinary(b, Sub);
                case Call c: return OfCall(c, Sub, now);
            }
            throw No("This part");
        }

        private static Part Row(string name, Func<string, (string Sql, bool IsBool)?> column)
            => column(name) is { } c ? (c.IsBool ? C($"{c.Sql} = 1") : V(c.Sql)) : throw No($"\"{name}\"");

        private static Part OfBinary(Binary b, Func<Node, Part> sub)
        {
            var l = sub(b.Left); var r = sub(b.Right);
            switch (b.Op)
            {
                case "and": return C($"(({Cond(l)}) AND ({Cond(r)}))");
                case "or": return C($"(({Cond(l)}) OR ({Cond(r)}))");
                case "==" or "!=":
                    var lv = Value(l); var rv = Value(r); var eq = b.Op == "==";
                    if (b.Right is Literal { Value: null }) return C($"({lv} IS {(eq ? "" : "NOT ")}NULL)");
                    if (b.Left is Literal { Value: null }) return C($"({rv} IS {(eq ? "" : "NOT ")}NULL)");
                    return eq ? C($"({lv} = {rv} OR ({lv} IS NULL AND {rv} IS NULL))")
                        : C($"({lv} <> {rv} OR ({lv} IS NULL AND {rv} IS NOT NULL) OR ({lv} IS NOT NULL AND {rv} IS NULL))");
                case "<" or "<=" or ">" or ">=": return C($"({Value(l)} {b.Op} {Value(r)})");
                case "+" or "-" or "*": return V($"({Value(l)} {b.Op} {Value(r)})");
                case "/": return V($"({Value(l)} / NULLIF({Value(r)}, 0))");
            }
            throw No($"The operator {b.Op}");
        }

        // the place of the fixed text (the second argument) in the text of the first
        private static string FixedText(Call c) => c.Args[1] is Literal { Value: string { Length: > 0 } text } ? text
            : throw No($"The second text of {c.Name} when it is not a fixed text");
        private static string FixedLength(Call c) => FixedText(c).Length.ToString(CultureInfo.InvariantCulture);
        private static string At(Call c, List<Part> a) => $"CHARINDEX({Text(FixedText(c))} COLLATE Latin1_General_BIN2, {Value(a[0])})";

        private static Part OfCall(Call c, Func<Node, Part> sub, DateTime now)
        {
            var a = c.Args.Select(sub).ToList();
            switch (c.Name)
            {
                case "today": return V($"CAST('{now.Date:yyyy-MM-dd}' AS datetime2)");
                case "now": return V($"CAST('{now:yyyy-MM-ddTHH:mm:ss}' AS datetime2)");
                case "isEmpty": return C($"({Value(a[0])} IS NULL OR LTRIM(RTRIM(CAST({Value(a[0])} AS nvarchar(max)))) = N'')");
                case "len": return V($"ISNULL(LEN({Value(a[0])}), 0)");
                case "lower": return V($"LOWER({Value(a[0])})");
                case "upper": return V($"UPPER({Value(a[0])})");
                // the text functions over a fixed text (case counts, as in Evaluate; the text itself may be empty)
                case "trim": return V($"LTRIM(RTRIM({Value(a[0])}))");
                case "contains": return C($"ISNULL({At(c, a)}, 0) > 0");
                case "startsWith": return C($"ISNULL({At(c, a)}, 0) = 1");
                case "before": return V($"(CASE WHEN {At(c, a)} > 0 THEN LEFT({Value(a[0])}, {At(c, a)} - 1) ELSE {Value(a[0])} END)");
                case "after": return V($"(CASE WHEN {At(c, a)} > 0 THEN SUBSTRING({Value(a[0])}, {At(c, a)} + {FixedLength(c)}, LEN({Value(a[0])})) "
                    + $"WHEN {Value(a[0])} IS NOT NULL THEN N'' END)");
                case "number": return V($"TRY_CAST(NULLIF(LTRIM(RTRIM({Value(a[0])})), N'') AS float)");   // null for a text that is no number
                case "abs": return V($"ABS({Value(a[0])})");
                case "year": return V($"YEAR({Value(a[0])})");
                case "month": return V($"MONTH({Value(a[0])})");
                case "day": return V($"DAY({Value(a[0])})");
                case "dateOf": return V($"COALESCE(CONVERT(nvarchar(10), {Value(a[0])}, 23), N'')");
                case "addDays": return V($"DATEADD(day, {Value(a[1])}, {Value(a[0])})");
                case "addWorkingDays": return WorkingDays(c, a);
                case "coalesce": return V($"COALESCE({string.Join(", ", a.Select(Value))})");
                case "if": return V($"(CASE WHEN {Cond(a[0])} THEN {Value(a[1])} ELSE {Value(a[2])} END)");
            }
            throw No($"The function {c.Name}");
        }

        // the C# form in T-SQL; the day off is a fixed day name (Monday = 0 counting from 1900-01-01), six working days per week
        private static Part WorkingDays(Call c, List<Part> a)
        {
            var off = 4;
            if (c.Args.Count > 2)
            {
                if (c.Args[2] is not Literal { Value: string day } || day.Any(char.IsDigit) || !Enum.TryParse<DayOfWeek>(day, true, out var dow)
                    || !Enum.IsDefined(dow)) throw No("A day off that is not a fixed day name");
                off = ((int)dow + 6) % 7;
            }
            var date = Value(a[0]); var count = $"CAST({Value(a[1])} AS int)";
            var gap = $"(({off} - (DATEDIFF(day, '19000101', {date}) % 7) + 7) % 7)";
            var next = $"(CASE WHEN {gap} = 0 THEN 7 ELSE {gap} END)";
            // 1 to 6: the n-th working day is in the week of the (n-1)/6 full weeks plus this many working days
            var rest = $"((({count} - 1) % 6) + 1)";
            return V($"(CASE WHEN {count} < 0 THEN NULL WHEN {count} = 0 THEN {date} ELSE DATEADD(day, 7 * (({count} - 1) / 6) + (CASE WHEN {rest} < "
                + $"{next} THEN {rest} ELSE {rest} + 1 END), {date}) END)");
        }
    }
}
