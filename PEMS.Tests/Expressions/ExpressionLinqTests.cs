using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json.Nodes;
using PEMS.Application.Expressions;

namespace PEMS.Tests.Expressions;

/// <summary>
/// SCRUM-1177 (B9): <see cref="CompiledExpression.ToLinq"/> gives what <see cref="CompiledExpression.Evaluate"/> gives. Every case of tools/js-tests/expression-cases.json that translates is run
/// both ways over typed rows (whole numbers, decimals, nullable fields, as an entity has them), as a value and as an in-memory LINQ predicate; a part the database cannot run the same way is
/// refused with "not-translatable".
/// </summary>
public sealed class ExpressionLinqTests
{
    public sealed class Row
    {
        public string? Status { get; set; }
        public decimal Amount { get; set; }
        public int Qty { get; set; }
        public string? Name { get; set; }
        public string? Title { get; set; }
        public string? Empty { get; set; }
        public int? Zero { get; set; }
        public decimal? Nothing { get; set; }
        public bool Flag { get; set; }
        public double? Rate { get; set; }
        public long Big { get; set; }
        public bool? Maybe { get; set; }
        public string? Note { get; set; }
        public DateTime Due { get; set; }       // SCRUM-1177: dates with a time of day, which neither engine counts
        public DateTime? Next { get; set; }
    }

    // the clock of both engines: Eval's ctx.Now and ToLinq's today()
    private static readonly DateTime Today = new(2026, 11, 16);

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "AGENTS.md"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repository root not found");
    }

    private static JsonObject Fixture() => (JsonObject)JsonNode.Parse(File.ReadAllText(Path.Combine(Root(), "tools", "js-tests", "expression-cases.json")))!;

    private static readonly string[] Roots = ["values", "user", "request"];

    // row A holds the values of the shared cases; B and C put nulls and other numbers where A has values
    private static IReadOnlyList<Row> Rows(JsonObject fixture)
    {
        var values = (JsonObject)fixture["context"]!["values"]!;
        return
        [
            new() { Status = (string?)values["status"], Amount = 150m, Qty = 3, Name = (string?)values["name"], Title = (string?)values["title"], Empty = "", Zero = 0, Nothing = null, Flag = true, Rate = 1.5, Big = 10, Maybe = true, Note = null,
                Due = new DateTime(2026, 11, 16, 8, 30, 0), Next = new DateTime(2026, 12, 10, 23, 59, 0) },
            new() { Status = null, Amount = 0.5m, Qty = -2, Name = null, Title = null, Empty = null, Zero = null, Nothing = 4.25m, Flag = false, Rate = null, Big = 3, Maybe = null, Note = "x",
                Due = new DateTime(2026, 11, 1), Next = null },
            new() { Status = "Final", Amount = 0m, Qty = 0, Zero = null, Nothing = null, Flag = false, Rate = 0, Big = 0, Maybe = false, Note = "Final",
                Due = new DateTime(2026, 12, 20, 17, 0, 0), Next = new DateTime(2026, 11, 16) },
        ];
    }

    private static ExpressionContext Context(Row row) => new(new Dictionary<string, object?>
    {
        ["values"] = typeof(Row).GetProperties().ToDictionary(p => char.ToLowerInvariant(p.Name[0]) + p.Name[1..], p => p.GetValue(row), StringComparer.Ordinal),
    }, Today);

    private static readonly ParameterExpression X = Expression.Parameter(typeof(Row), "x");

    // "values.amount" is the field Amount of the row; any other name has no field
    private static Expression? Field(string name)
        => name.StartsWith("values.", StringComparison.Ordinal) && typeof(Row).GetProperty(name[7..], BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase) is { } pi
            ? Expression.Property(X, pi) : null;

    private static JsonNode? ToJson(object? v) => v switch
    {
        null => null,
        bool b => JsonValue.Create(b),
        double d => JsonValue.Create(d),
        string s => JsonValue.Create(s),
        DateTime d => JsonValue.Create(d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),   // SCRUM-1177: a LINQ date is the day Eval gives as ISO text
        _ => JsonValue.Create(v.ToString()),
    };

    // runs one expression both ways over every row; returns false when it does not translate
    private static bool Both(string source, IReadOnlyList<Row> rows, List<string> failures, JsonNode? expectOnFirst = null, bool checkExpect = false)
    {
        CompiledExpression compiled;
        try { compiled = ExpressionCompiler.Compile(source, Roots); }
        catch (ExpressionException) { return false; }   // the engine's own tests cover what does not compile
        Expression body;
        try { body = compiled.ToLinq(Field, Today); }
        catch (ExpressionException ex)
        {
            if (ex.Code != "not-translatable") failures.Add($"{source}: ToLinq threw {ex.Code}, only not-translatable is expected");
            return false;
        }
        var value = Expression.Lambda<Func<Row, object?>>(Expression.Convert(body, typeof(object)), X).Compile();
        Expression<Func<Row, bool>>? predicate = body.Type == typeof(bool?) ? Expression.Lambda<Func<Row, bool>>(Expression.Equal(body, Expression.Constant(true, typeof(bool?))), X) : null;
        for (var i = 0; i < rows.Count; i++)
        {
            var ctx = Context(rows[i]);
            object? expected;
            try { expected = compiled.Evaluate(ctx); }
            catch (ExpressionException ex) { failures.Add($"{source} (row {i}): translated, but Evaluate threw {ex.Code}"); continue; }
            var actual = value(rows[i]);
            if (!JsonNode.DeepEquals(ToJson(expected), ToJson(actual)))
                failures.Add($"{source} (row {i}): Evaluate gave {ToJson(expected)?.ToJsonString() ?? "null"}, LINQ gave {ToJson(actual)?.ToJsonString() ?? "null"}");
            if (i == 0 && checkExpect && !JsonNode.DeepEquals(expectOnFirst, ToJson(actual)))
                failures.Add($"{source}: the shared case expects {expectOnFirst?.ToJsonString() ?? "null"}, LINQ gave {ToJson(actual)?.ToJsonString() ?? "null"}");
            // as a filter: the in-memory LINQ predicate keeps the row exactly when the engine's condition holds
            if (predicate is not null && new[] { rows[i] }.AsQueryable().Where(predicate).Any() != compiled.EvaluateCondition(ctx))
                failures.Add($"{source} (row {i}): the LINQ predicate and EvaluateCondition disagree");
        }
        return true;
    }

    [Fact]
    public void Every_translatable_shared_case_gives_the_engines_answer_as_a_LINQ_value_and_predicate()
    {
        var fixture = Fixture();
        var rows = Rows(fixture);
        var failures = new List<string>();
        var translated = 0;
        foreach (var c in (JsonArray)fixture["cases"]!)
            if (c!["error"] is null && Both((string)c["expr"]!, rows, failures, c["expect"], checkExpect: true)) translated++;
            else if (c["error"] is not null && Both((string)c["expr"]!, rows, failures)) failures.Add($"{c["expr"]}: the engine gives the error {c["error"]}, yet it translated");
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
        Assert.True(translated >= 25, $"only {translated} shared cases translated");
    }

    [Theory]
    // decimal and int mixes
    [InlineData("values.amount + values.qty")]
    [InlineData("values.amount * values.zero")]
    [InlineData("values.nothing - values.qty")]
    [InlineData("values.amount / 3")]
    [InlineData("values.amount / -2")]
    [InlineData("values.rate * values.big")]
    [InlineData("values.amount == values.qty * 50")]
    [InlineData("values.nothing <= values.amount")]
    // null
    [InlineData("values.nothing == null")]
    [InlineData("values.nothing != null")]
    [InlineData("values.zero == 0")]
    [InlineData("values.zero == values.nothing")]
    [InlineData("values.status == values.note")]
    [InlineData("values.status == values.qty")]
    [InlineData("values.maybe == null")]
    [InlineData("values.maybe and values.flag")]
    [InlineData("values.maybe or not values.maybe")]
    [InlineData("not (values.nothing < 3)")]
    [InlineData("not (values.nothing >= values.zero)")]
    [InlineData("-values.nothing")]
    [InlineData("null + values.qty")]
    [InlineData("null == null")]
    [InlineData("values.nothing > null")]
    [InlineData("values.status + values.name")]
    [InlineData("values.note + 'x'")]
    // coalesce, abs, min, max
    [InlineData("coalesce(values.nothing, values.zero, values.qty) * 2")]
    [InlineData("coalesce(values.note, values.status, 'none')")]
    [InlineData("coalesce(values.maybe, values.flag)")]
    [InlineData("coalesce(null, values.nothing)")]
    [InlineData("abs(values.nothing - values.amount)")]
    [InlineData("abs(values.nothing)")]
    [InlineData("min(values.nothing, values.qty, values.amount)")]
    [InlineData("max(values.nothing, values.zero)")]
    [InlineData("min(values.nothing, null)")]
    // SCRUM-1177: dates (the day only), today() and addDays
    [InlineData("values.due < today()")]
    [InlineData("values.due <= today()")]
    [InlineData("values.next <= addDays(today(), 30)")]
    [InlineData("values.next >= values.due")]
    [InlineData("values.due == today()")]
    [InlineData("values.next != values.due")]
    [InlineData("values.next == null")]
    [InlineData("values.due == '2026-11-16'")]
    [InlineData("'2026-11-01' < values.next")]
    [InlineData("not (values.next < today())")]
    [InlineData("addDays(values.next, -3) < values.due")]
    [InlineData("coalesce(values.next, values.due) <= today()")]
    [InlineData("values.status == 'Alert' or values.next < today()")]
    [InlineData("values.next > null")]
    [InlineData("addDays(today(), 30)")]
    [InlineData("addDays(values.next, 1)")]
    [InlineData("addDays('2026-11-16T08:00', 1)")]
    [InlineData("addDays(null, 1)")]
    [InlineData("addDays('none', 1)")]
    public void Nulls_coalesce_and_mixed_numbers_give_the_engines_answer(string source)
    {
        var failures = new List<string>();
        Assert.True(Both(source, Rows(Fixture()), failures), $"{source} did not translate");
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Theory]
    [InlineData("values.amount % 2")]                     // no modulo of real numbers in the database
    [InlineData("values.amount / values.qty")]            // the engine stops on a zero divisor; the database cannot say so
    [InlineData("values.amount / 0")]
    [InlineData("values.status < 'b'")]                   // texts are ordered by the database's collation
    [InlineData("values.flag ? 1 : 2")]
    [InlineData("if(values.flag, 1, 2)")]
    [InlineData("values.status in ['Draft']")]
    [InlineData("len(values.status)")]
    [InlineData("values.nothing and true")]               // the engine gives false for null and an error for a number
    [InlineData("values.qty + 'x'")]
    [InlineData("coalesce(values.status, values.qty)")]
    [InlineData("min(1, 2, 3, 4, 5)")]
    [InlineData("values.unknown == 1")]
    [InlineData("user.name == 'x'")]
    // SCRUM-1177: dates mix only with dates and a literal day
    [InlineData("values.due < '2026-11'")]                // a text that is not a day is ordered as text by Eval
    [InlineData("values.due == values.status")]
    [InlineData("values.due < values.qty")]
    [InlineData("addDays(values.due, 1.5)")]              // a database adds whole days
    [InlineData("addDays(values.due, values.qty)")]
    [InlineData("addDays(values.qty, 1)")]
    [InlineData("values.due + 1")]
    [InlineData("values.due and true")]
    [InlineData("year(values.due)")]
    [InlineData("diffDays(values.due, today())")]
    public void A_part_the_database_cannot_run_the_engines_way_is_not_translatable(string source)
    {
        var compiled = ExpressionCompiler.Compile(source, Roots);
        Assert.Equal("not-translatable", Assert.Throws<ExpressionException>(() => compiled.ToLinq(Field)).Code);
    }
}
