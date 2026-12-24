using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Grids;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1090 (batch B5): rows.read, a step that reads the rows of a grid data source for the steps after it.
//   { "as": "top", "handler": "rows.read", "values": { "classId": "field:classId" }, "parameters": {
//       "source": "top-items", "args": { "classId": "param:classId?" }, "maxRows": 20,
//       "first": { "best": "name" },                                              a value of the first row (empty without a row)
//       "texts": { "summary": { "row": "{name}={count} times", "separator": "; " } } } }     one text over all rows
// SCRUM-1350: "counts": { "late": "row.days > 30" }     the number of rows an expression over row and values holds for; a text takes the same rows with "where", at most "limit" of them, and
// ends with "more" when rows were left out ({more} is their number): { "row": "{tag}", "separator": ", ", "where": "row.state == 'late'", "limit": 20, "more": " (+{more})" }.
// SCRUM-1119: in place of source, "lines": { of, limit, separator, cells } reads the lines of a step value as the rows (RowsOfLines).
// SCRUM-1384: "all": true in place of maxRows counts every row, in batches (RowsInBatches.cs); a text then has no limit.
// It returns count, the names of first, of counts and of texts. args are the args of rows-pipeline over the values of the step. The source is read as the signed-in user, with its own
// permission, gate and row access; a refused source refuses the step, or with "optional": true (SCRUM-1374) gives it no rows.
public sealed class RowsReadStep(IServiceScopeFactory scopes) : IActionHandler, IStepResultKeys, IAccessGate<ActionInvocation>
{
    public const string HandlerKey = "rows.read";
    public const int DefaultRows = 200, MaxRows = 5000;
    public static readonly IReadOnlyCollection<string> Roots = ["row", "values"];
    private static readonly CatalogInputs Properties = CatalogInputs.Of("action:rows.read"), TextProperties = CatalogInputs.Of("action:rows.read.text");
    private static readonly Regex Name = new("^[a-z][A-Za-z0-9]{0,40}$", RegexOptions.Compiled), Slot = new(@"\{([A-Za-z][A-Za-z0-9_-]*)\}", RegexOptions.Compiled);

    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyCollection<string>? ReturnedKeys(JsonObject? parameters)
        => [.. (parameters?["first"] as JsonObject ?? []).Select(f => f.Key), .. (parameters?["counts"] as JsonObject ?? []).Select(c => c.Key), .. (parameters?["texts"] as JsonObject ?? []).Select(t => t.Key), "count"];

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        if (parameters is null) return [new("/source", "required", "Def_Err_Required", "source is the key of a grid data source.")];
        foreach (var name in Properties.Unknown(parameters)) errors.Add(new("/" + name, "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not a parameter of rows.read."));
        CheckSource(parameters, MaxRows, errors);
        RowsInBatches.Check(parameters, errors);
        if (RowsInBatches.Asked(parameters) && (parameters["texts"] as JsonObject ?? []).Any(t => t.Value?["limit"] is not null)) errors.Add(new("/texts", "overlap", "Def_Err_Type", "With all a text is made of every row; leave its limit out."));
        if (parameters["optional"] is { } optional && !(optional is JsonValue o && o.TryGetValue<bool>(out _))) errors.Add(new("/optional", "wrong-type", "Def_Err_Type", "optional is true or false."));
        var names = new HashSet<string>(StringComparer.Ordinal) { "count" };
        foreach (var section in new[] { "first", "counts", "texts" })
        {
            if (parameters[section] is not { } node) continue;
            if (node is not JsonObject { Count: > 0 and <= 30 } values) { errors.Add(new("/" + section, "wrong-type", "Def_Err_Type", section + " is an object of 1 to 30 values.")); continue; }
            foreach (var (name, value) in values)
            {
                var at = $"/{section}/{name}";
                if (!Name.IsMatch(name) || !names.Add(name)) errors.Add(new(at, "invalid-name", "Def_Err_Key", "A value has a name of letters and digits that starts with a small letter, each once; count is the number of rows."));
                if (section == "counts") { Condition(value, at, errors); continue; }
                if (section == "texts" && value is JsonObject composed)
                {
                    if (composed["where"] is { } where) Condition(where, at + "/where", errors);
                    if (composed["limit"] is { } limit && !(limit is JsonValue number && number.TryGetValue<int>(out var most) && most is >= 1 and <= MaxRows)) errors.Add(new(at + "/limit", "out-of-range", "Def_Err_Range", $"limit is a whole number from 1 to {MaxRows}."));
                    if (composed["more"] is { } more && (EntityJson.Str(more) is not { Length: > 0 } || composed["limit"] is null)) errors.Add(new(at + "/more", "wrong-type", "Def_Err_Type", "more is the text after a list that limit cut."));
                }
                if (section == "first" ? EntityJson.Str(value) is not { Length: > 0 } : value is not JsonObject text || TextProperties.Unknown(text).Any() || EntityJson.Str(text["row"]) is not { Length: > 0 } || text["separator"] is { } s && EntityJson.Str(s) is null)
                    errors.Add(new(at, "wrong-type", "Def_Err_Type", section == "first" ? "A value of first names a column of the source." : "A text is { row, separator }: the text of one row with {column} places."));
            }
        }
        return errors;
    }

    private static void Condition(JsonNode? node, string at, List<DefinitionFieldError> errors)
    {
        if (EntityJson.Str(node) is not { Length: > 0 } source) errors.Add(new(at, "wrong-type", "Def_Err_Type", "An expression over row and values is expected."));
        else if (!ExpressionCompiler.TryCompile(source, out _, out var problem, Roots)) errors.Add(new(at, problem!.Code, "Def_Err_Expression", problem.Message));
    }

    /// <summary>The check of <c>source</c> (or <c>lines</c> in its place), <c>args</c> and <c>maxRows</c>, shared with the step that writes one record per row.</summary>
    internal static void CheckSource(JsonObject parameters, int most, List<DefinitionFieldError> errors)
    {
        if (parameters[RowsOfLines.Parameter] is { } lines)
        {
            if (parameters["source"] is not null) errors.Add(new("/source", "required", "Def_Err_Required", "The rows come from source or from lines, one of the two."));
            RowsOfLines.Check(lines, most, errors);
        }
        else if (!Slug.IsValid(EntityJson.Str(parameters["source"]))) errors.Add(new("/source", "required", "Def_Err_Required", "source is the key of a grid data source."));
        if (parameters["args"] is { } args && (args is not JsonObject map || map.Any(a => EntityJson.Str(a.Value) is not { } text || !(text.StartsWith("param:", StringComparison.Ordinal) && text.TrimEnd('?').Length > 6 || text.StartsWith("literal:", StringComparison.Ordinal)))))
            errors.Add(new("/args", "wrong-type", "Def_Err_Type", "args maps a filter of the source to param:value, param:value? or literal:text; the values are the step's."));
        if (parameters["maxRows"] is { } max && !(max is JsonValue v && v.TryGetValue<int>(out var number) && number >= 1 && number <= most)) errors.Add(new("/maxRows", "out-of-range", "Def_Err_Range", $"maxRows is a whole number from 1 to {most}."));
    }

    public async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        return Optional(invocation.Parameters) || EntityJson.Str(invocation.Parameters?["source"]) is not { } source
            || await scope.ServiceProvider.GetRequiredService<DataSourceExecutor>().AccessAsync(source, invocation.Culture, invocation.Roles, invocation.UserName, "core", ct) == DataStatus.Ok;
    }

    /// <summary>The rows of the source (or of the lines) of a step for its values (no rows when a required value is empty), or the refusal.</summary>
    internal static async Task<(IReadOnlyList<Dictionary<string, object?>> Rows, ActionOutcome? Refused)> RowsAsync(IServiceProvider services, ActionInvocation invocation, int defaultRows, CancellationToken ct)
    {
        var p = invocation.Parameters!;
        if (p[RowsOfLines.Parameter] is JsonObject lines) return (RowsOfLines.Read(lines, invocation.Values), null);
        if (RowsPipelineProvider.Filters(p["args"] as JsonObject, invocation.Values) is not { } filters) return ([], null);
        var maxRows = p["maxRows"] is JsonValue v && v.TryGetValue<int>(out var most) ? most : defaultRows;
        return await GuardedAsync(() => RowsPipelineProvider.ReadAsync(services.GetRequiredService<DataSourceExecutor>(), EntityJson.Str(p["source"])!, filters, maxRows, invocation.Culture, invocation.Roles, invocation.UserName, ct));
    }

    /// <summary>What <paramref name="read"/> gives, or the refusal its source ends with.</summary>
    internal static async Task<(IReadOnlyList<T> Rows, ActionOutcome? Refused)> GuardedAsync<T>(Func<Task<List<T>>> read)
    {
        try { return (await read(), null); }
        catch (UnauthorizedAccessException) { return ([], ActionOutcome.Refused(TranslatableText.Of(("en", "You may not do this."), ("fa", "اجازه‌ی انجام این کار را ندارید.")))); }
        catch (GridQueryException ex) { return ([], ActionOutcome.Refused(TranslatableText.Of(("en", ex.Message), ("fa", "ردیف‌های لازم برای این کنش خوانده نشدند: " + ex.Message)))); }
    }

    private static bool Optional(JsonObject? parameters) => parameters?["optional"] is JsonValue o && o.TryGetValue<bool>(out var optional) && optional;

    internal static string? Show(object? value) => value is null ? null : EntityJson.Show(RecordValues.Shown(value));

    /// <summary>A text with its {column} places filled from a row.</summary>
    internal static string Fill(string text, Dictionary<string, object?> row) => Slot.Replace(text, m => Show(row.GetValueOrDefault(m.Groups[1].Value)) ?? "");

    /// <summary>What the step returns for the rows: their number, the named columns of the first one, the counts and the composed texts. An expression that cannot be worked out for a row does not hold for it. Pure.</summary>
    public static Dictionary<string, string?> Returned(JsonObject parameters, IReadOnlyList<Dictionary<string, object?>> rows, IReadOnlyDictionary<string, string?>? values = null)
    {
        var given = (values ?? new Dictionary<string, string?>()).ToDictionary(v => v.Key, v => (object?)v.Value, StringComparer.Ordinal);
        List<Dictionary<string, object?>> Kept(string? where)
        {
            if (where is null) return [.. rows];
            var compiled = ExpressionCompiler.Compile(where, Roots);
            return rows.Where(row =>
            {
                try { return compiled.EvaluateCondition(new ExpressionContext(new Dictionary<string, object?>(StringComparer.Ordinal) { ["row"] = row.ToDictionary(r => r.Key, r => RecordValues.Shown(r.Value), StringComparer.Ordinal), ["values"] = given }, DateTime.Now)); }
                catch (ExpressionException) { return false; }
            }).ToList();
        }
        var returned = new Dictionary<string, string?>(StringComparer.Ordinal) { ["count"] = rows.Count.ToString(CultureInfo.InvariantCulture) };
        foreach (var (name, column) in parameters["first"] as JsonObject ?? []) returned[name] = rows.Count == 0 ? null : Show(rows[0].GetValueOrDefault(EntityJson.Str(column) ?? ""));
        foreach (var (name, condition) in parameters["counts"] as JsonObject ?? []) returned[name] = Kept(EntityJson.Str(condition) ?? "false").Count.ToString(CultureInfo.InvariantCulture);
        foreach (var (name, text) in parameters["texts"] as JsonObject ?? [])
        {
            var kept = Kept(EntityJson.Str(text?["where"]));
            var shown = text?["limit"] is JsonValue v && v.TryGetValue<int>(out var limit) ? kept.Take(limit).ToList() : kept;
            returned[name] = string.Join(Separator(text), shown.Select(row => Fill(EntityJson.Str(text?["row"]) ?? "", row)))
                + (shown.Count < kept.Count ? (EntityJson.Str(text?["more"]) ?? "").Replace("{more}", (kept.Count - shown.Count).ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal) : "");
        }
        return returned;
    }

    private static string Separator(JsonNode? text) => EntityJson.Str(text?["separator"]) ?? "; ";

    /// <summary>What two batches of rows return together: the numbers added, the texts one after the other, the first row of the first batch. Pure.</summary>
    public static Dictionary<string, string?> Together(JsonObject parameters, Dictionary<string, string?> sum, IReadOnlyDictionary<string, string?> part)
    {
        foreach (var name in (parameters["counts"] as JsonObject ?? []).Select(c => c.Key).Append("count"))
            sum[name] = (int.Parse(sum[name]!, CultureInfo.InvariantCulture) + int.Parse(part[name]!, CultureInfo.InvariantCulture)).ToString(CultureInfo.InvariantCulture);
        foreach (var (name, text) in parameters["texts"] as JsonObject ?? [])
            sum[name] = string.Join(Separator(text), new[] { sum[name], part[name] }.Where(t => !string.IsNullOrEmpty(t)));
        return sum;
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var p = invocation.Parameters!;
        Dictionary<string, string?>? returned = null;
        await foreach (var (rows, refused) in RowsInBatches.ReadAsync(scope.ServiceProvider, invocation, DefaultRows, ct))
        {
            if (refused is not null && !Optional(p)) return refused;
            var part = Returned(p, rows, invocation.Values);
            returned = returned is null ? part : Together(p, returned, part);
        }
        return ActionOutcome.Done(null, null, returned ?? Returned(p, [], invocation.Values));
    }
}
