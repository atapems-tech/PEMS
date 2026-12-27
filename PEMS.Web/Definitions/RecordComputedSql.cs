using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>
/// the user's filter and sort of a record grid by a computed column or a composed label, in the database, so they work on a list of any size; no input to
/// write. The value is the one the column shows: what its expression gives over the fields, lookups and counts of the row and the columns before it, then its
/// <c>texts</c>. A column the database cannot work out (a gate, a function without a SQL form) is null here, and the list is narrowed after it is read
/// (<see cref="RecordWholeList"/>).
/// </summary>
/// <param name="parameters">The parameters of the grid: its <c>computed</c> columns and its <c>labels</c>.</param>
/// <param name="given">The value of a field, a lookup or a count of the row, or null when the row has no such name that the database knows.</param>
/// <param name="contextAsync">The user, the site, the clock and the permissions the expressions ask (<see cref="ContextAsync"/>), read once and only when a
/// computed column is asked.</param>
public sealed class RecordComputedSql(IReadOnlyDictionary<string, string?> parameters, string? culture, Func<string, Task<(string Sql, SqlKind Kind)?>> given,
    Func<IEnumerable<JsonObject>, Task<ExpressionContext>> contextAsync)
{
    private readonly List<JsonObject> _computed = List(parameters, "computed"), _labels = List(parameters, "labels");
    private ExpressionContext? _context;

    private static List<JsonObject> List(IReadOnlyDictionary<string, string?> parameters, string key)
        => (JsonNode.Parse(parameters.GetValueOrDefault(key) ?? "[]") as JsonArray ?? []).OfType<JsonObject>().ToList();

    /// <summary>The column of that name as a filter and a sort compare it; null when it has no value in the database.</summary>
    public async Task<RecordShownColumns.Column?> OfAsync(string name)
    {
        if (await ValueAsync(name, _computed.Count, added: true) is not { Kind: not SqlKind.Nothing } value) return null;
        var type = value.Kind switch { SqlKind.Text => "text", SqlKind.YesNo => "bool", _ => "decimal" };
        return new(value.Kind is SqlKind.Number or SqlKind.Whole ? $"ROUND({value.Sql}, 6)"
            : value.Sql, new RecordField(name, type, null, false, 28, 6, false, false, null, null, null, null, null, null));
    }

    // what the row holds under a name when the computed column number `before` is worked out: the last computed column before it, else a label, else what the
    // row was read with
    private async Task<(string Sql, SqlKind Kind)?> ValueAsync(string name, int before, bool added = false)
    {
        bool Named(JsonObject c) => string.Equals(Str(c["name"]), name, added ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        var at = before - 1;
        while (at >= 0 && !Named(_computed[at])) at--;
        if (at >= 0) return await ComputedAsync(_computed[at], at);
        if (_labels.LastOrDefault(Named) is { } label) return await LabelAsync(Str(label["template"]) ?? "");
        return added ? null : await given(name);
    }

    private async Task<(string Sql, SqlKind Kind)?> ComputedAsync(JsonObject column, int at)
    {
        // a gate, a parameter or a relation
        if (!ExpressionCompiler.TryCompile(Str(column["expression"]) ?? "", out var expression, out _, RecordReadColumns.Roots)) return null;
        var values = new Dictionary<string, (string Sql, SqlKind Kind)?>(StringComparer.Ordinal);
        foreach (var name in expression!.Reads("row", out _)) values[name] = await ValueAsync(name, at);
        try
        {
            var value = expression.ToSqlValue(name => values.GetValueOrDefault(name), _context ??= await contextAsync(_computed));
            return (Shown(column, value.Sql, value.Kind), column["texts"] is null ? value.Kind : SqlKind.Text);
        }
        catch (ExpressionException) { return null; }
    }

    private async Task<(string Sql, SqlKind Kind)?> LabelAsync(string template)
    {
        var parts = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in RecordLookups.Names(template))
            if (await given(name) is { Kind: SqlKind.Text } part) parts[name] = part.Sql;
            else return null;
        return parts.Count == 0 ? null : (RecordLabelTemplates.Text(template, n => parts[n]), SqlKind.Text);
    }

    // the texts of a column (RecordReadColumns.Text): only a text or a yes/no value is a key here
    private string Shown(JsonObject column, string sql, SqlKind kind)
    {
        if (column["texts"] is not JsonObject texts || kind == SqlKind.Nothing) return sql;
        if (kind is not (SqlKind.Text or SqlKind.YesNo)) throw new ExpressionException("not-translatable", "The texts of a number have no database value.");
        if (texts.Any(t => new[] { "fa", "en" }.Any(l => RecordReadColumns.Slot.IsMatch(Str(t.Value?[l]) ?? ""))))
            throw new ExpressionException("not-translatable", "A text with a column in it has no database value.");
        static string Quoted(string text) => "N'" + text.Replace("'", "''", StringComparison.Ordinal) + "'";
        string Text(string key) => Quoted(RecordReadColumns.Text(column, key, culture) as string ?? key);
        if (kind == SqlKind.YesNo) return $"(CASE {sql} WHEN 1 THEN {Text("true")} WHEN 0 THEN {(texts["false"] is null ? "NULL" : Text("false"))} END)";
        return $"(CASE {string.Concat(texts.Select(t => $"WHEN {sql} = {Quoted(t.Key)} COLLATE Latin1_General_BIN2 THEN {Text(t.Key)} "))}ELSE {sql} END)";
    }

    /// <summary>A field of the row as its expressions see it: a date is its text, a number a float.</summary>
    public static (string Sql, SqlKind Kind) Field(RecordField field, string sql) => field.Type switch
    {
        "date" or "datetime" => ($"CONVERT(nvarchar(19), CAST({sql} AS datetime2), 126)", SqlKind.Text),
        "number" or "lookup" => ($"CAST({sql} AS float)", SqlKind.Whole),
        "decimal" => ($"CAST({sql} AS float)", SqlKind.Number),
        "bool" => (sql, SqlKind.YesNo),
        _ => (sql, SqlKind.Text),
    };

    /// <summary>What the expressions of <paramref name="computed"/> see besides the row: the user and the site, the clock, and the permissions they ask that
    /// the reader has.</summary>
    internal static async Task<ExpressionContext> ContextAsync(IServiceProvider services, PEMSDbContext db, IEnumerable<JsonObject> computed,
        IReadOnlyCollection<string> roles, string? userName, CancellationToken ct)
    {
        var expressions = computed.Select(c => Str(c["expression"])).OfType<string>().ToList();
        var permissions = new List<string>();
        foreach (var asked in expressions.SelectMany(x => ExpressionCompiler.TryCompile(x, out var e, out _, RecordReadColumns.Roots) ? e!.Permissions : [])
            .Distinct(StringComparer.Ordinal))
            if (await services.GetRequiredService<IDefinitionAccess>().CanOpenAsync(asked, roles, ct)) permissions.Add(asked);
        var user = await RecordReadColumns.UserAsync(db, userName, roles, expressions, ct);
        return new(new Dictionary<string, object?> { ["user"] = user, ["site"] = RecordReadColumns.SiteOf(services) }, Clock.Now) { Permissions = permissions };
    }
}
