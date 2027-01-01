using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Grids;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// rows.read, a step that reads the rows of a grid data source for the steps after it.
public sealed class RowsReadStep(IServiceScopeFactory scopes) : DefinitionHandler(HandlerKey), IActionHandler, IStepResultKeys, IAccessGate<ActionInvocation>
{
    public const string HandlerKey = "rows.read";
    public const int DefaultRows = 200, MaxRows = 5000;
    public static readonly IReadOnlyCollection<string> Roots = ["row", "values"];
    private static readonly CatalogInputs TextProperties = CatalogInputs.Of("action:rows.read.text");
    private static readonly Regex Name = new("^[a-z][A-Za-z0-9]{0,40}$", RegexOptions.Compiled),
        Slot = new(@"\{([A-Za-z][A-Za-z0-9_-]*)\}", RegexOptions.Compiled);

    public IReadOnlyCollection<string>? ReturnedKeys(JsonObject? parameters)
        => [.. (parameters?["first"] as JsonObject ?? []).Select(f => f.Key), .. (parameters?["counts"] as JsonObject ?? []).Select(c => c.Key),
            .. (parameters?["texts"] as JsonObject ?? []).Select(t => t.Key), "count"];

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (parameters is null) { errors.Required("/source", "source is the key of a grid data source."); return; }
        CheckSource(parameters, MaxRows, errors);
        RowsInBatches.Check(parameters, errors);
        if (RowsInBatches.Asked(parameters) && (parameters["texts"] as JsonObject ?? []).Any(t => t.Value?["limit"] is not null))
            errors.Add(new("/texts", "overlap", "Def_Err_Type", "With all a text is made of every row; leave its limit out."));
        var names = new HashSet<string>(StringComparer.Ordinal) { "count" };
        foreach (var section in new[] { "first", "counts", "texts" })
        {
            if (parameters[section] is not { } node) continue;
            if (node is not JsonObject { Count: > 0 and <= 30 } values)
                { errors.WrongType("/" + section, section + " is an object of 1 to 30 values."); continue; }
            foreach (var (name, value) in values)
            {
                var at = $"/{section}/{name}";
                if (!Name.IsMatch(name) || !names.Add(name))
                    errors.InvalidName(at, "A value has a name of letters and digits that starts with a small letter, each once; count is the number of rows.");
                if (section == "counts") { Condition(value, at, errors); continue; }
                if (section == "texts" && value is JsonObject composed)
                {
                    if (composed["where"] is { } where) Condition(where, at + "/where", errors);
                    if (composed["limit"] is { } limit && WholeNumber(limit) is not (>= 1 and <= MaxRows))
                        errors.Add(new(at + "/limit", "out-of-range", "Def_Err_Range", $"limit is a whole number from 1 to {MaxRows}."));
                    if (composed["more"] is { } more && (!IsText(more) || composed["limit"] is null))
                        errors.WrongType(at + "/more", "more is the text after a list that limit cut.");
                }
                if (section == "first" ? Str(value) is not { Length: > 0 } : value is not JsonObject text || TextProperties.Unknown(text).Any()
                    || !IsText(text["row"]) || text["separator"] is { } s && Str(s) is null && !IsInBoth(s))
                    errors.WrongType(at, section == "first" ? "A value of first names a column of the source."
                        : "A text is { row, separator }: the text of one row with {column} places, one for all or in fa and en.");
            }
        }
    }

    private static void Condition(JsonNode? node, string at, List<DefinitionFieldError> errors)
    {
        if (Str(node) is not { Length: > 0 } source) errors.WrongType(at, "An expression over row and values is expected.");
        else if (!ExpressionCompiler.TryCompile(source, out _, out var problem, Roots))
            errors.Add(new(at, problem!.Code, "Def_Err_Expression", problem.Message));
    }

    /// <summary>The check of <c>source</c> (or <c>lines</c> in its place), <c>args</c> and <c>maxRows</c>, shared with the step that writes one record per
    /// row.</summary>
    internal static void CheckSource(JsonObject parameters, int most, List<DefinitionFieldError> errors)
    {
        if (parameters[RowsOfLines.Parameter] is { } lines)
        {
            if (parameters["source"] is not null) errors.Required("/source", "The rows come from source or from lines, one of the two.");
            RowsOfLines.Check(lines, most, errors);
        }
        else if (!Slug.IsValid(Str(parameters["source"]))) errors.Required("/source", "source is the key of a grid data source.");
        if (parameters["args"] is { } args
            && (args is not JsonObject map
            || map.Any(a => Str(a.Value) is not { } text
            || !(text.StartsWith("param:", StringComparison.Ordinal) && text.TrimEnd('?').Length > 6
            || text.StartsWith("literal:", StringComparison.Ordinal)))))
            errors.WrongType("/args", "args maps a filter of the source to param:value, param:value? or literal:text; the values are the step's.");
        if (parameters["maxRows"] is { } max && !(WholeNumber(max) is { } number && number >= 1 && number <= most))
            errors.Add(new("/maxRows", "out-of-range", "Def_Err_Range", $"maxRows is a whole number from 1 to {most}."));
    }

    public async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        return On(invocation.Parameters?["optional"]) || Str(invocation.Parameters?["source"]) is not { } source
            || await scope.ServiceProvider.GetRequiredService<DataSourceExecutor>()
                .AccessAsync(source, invocation.Culture, invocation.Roles, invocation.UserName, "core", ct) == DataStatus.Ok;
    }

    /// <summary>The rows of the source (or of the lines) of a step for its values (no rows when a required value is empty), or the refusal.</summary>
    internal static async Task<(IReadOnlyList<Dictionary<string, object?>> Rows, ActionOutcome? Refused)> RowsAsync(IServiceProvider services,
        ActionInvocation invocation, int defaultRows, CancellationToken ct)
    {
        var p = invocation.Parameters!;
        if (p[RowsOfLines.Parameter] is JsonObject lines) return (RowsOfLines.Read(lines, invocation.Values), null);
        if (RowsPipelineProvider.Filters(p["args"] as JsonObject, invocation.Values) is not { } filters) return ([], null);
        var maxRows = WholeNumber(p["maxRows"]) ?? defaultRows;
        return await GuardedAsync(() => RowsPipelineProvider.ReadAsync(services.GetRequiredService<DataSourceExecutor>(), Str(p["source"])!, filters, maxRows,
            invocation.Culture, invocation.Roles, invocation.UserName, ct));
    }

    /// <summary>What <paramref name="read"/> gives, or the refusal its source ends with.</summary>
    internal static async Task<(IReadOnlyList<T> Rows, ActionOutcome? Refused)> GuardedAsync<T>(Func<Task<List<T>>> read)
    {
        try { return (await read(), null); }
        catch (UnauthorizedAccessException) { return ([], ActionOutcome.NotPermitted); }
        catch (GridQueryException ex) when (ex.ForUser) { return ([], ActionOutcome.Refused(TranslatableText.Literal(ex.Message))); }
        catch (GridQueryException ex)
        {
            BrokenConditions.Told(ex);
            return ([], ActionOutcome.Refused(EngineText("record.rowsNotRead")));
        }
    }

    // a text for every language, or one in fa and en
    private static bool IsText(JsonNode? text) => Str(text) is { Length: > 0 } || IsInBoth(text);

    internal static string? Show(object? value) => value is null ? null : EntityJson.Show(RecordValues.Shown(value));

    internal static string Fill(string text, Dictionary<string, object?> row) => Slot.Replace(text, m => Show(row.GetValueOrDefault(m.Groups[1].Value)) ?? "");

    /// <summary>What the step returns for the rows: their number, the named columns of the first one, the counts and the composed texts. Pure.</summary>
    public static Dictionary<string, string?> Returned(JsonObject parameters, IReadOnlyList<Dictionary<string, object?>> rows,
        IReadOnlyDictionary<string, string?>? values = null, string? culture = null)
    {
        var given = (values ?? new Dictionary<string, string?>()).ToDictionary(v => v.Key, v => (object?)v.Value, StringComparer.Ordinal);
        List<Dictionary<string, object?>> Kept(string? where)
        {
            if (where is null) return [.. rows];
            var compiled = ExpressionCompiler.Compile(where, Roots);
            return rows.Where(row => compiled.EvaluateCondition(new ExpressionContext(new Dictionary<string, object?>(StringComparer.Ordinal)
                { ["row"] = row.ToDictionary(r => r.Key, r => RecordValues.Shown(r.Value), StringComparer.Ordinal), ["values"] = given }, Clock.Now))).ToList();
        }
        var returned = new Dictionary<string, string?>(StringComparer.Ordinal) { ["count"] = rows.Count.ToString(CultureInfo.InvariantCulture) };
        foreach (var (name, column) in parameters["first"] as JsonObject ?? [])
            returned[name] = rows.Count == 0 ? null : Show(rows[0].GetValueOrDefault(Str(column) ?? ""));
        foreach (var (name, condition) in parameters["counts"] as JsonObject ?? [])
            returned[name] = Kept(Str(condition) ?? "false").Count.ToString(CultureInfo.InvariantCulture);
        foreach (var (name, text) in parameters["texts"] as JsonObject ?? [])
        {
            var kept = Kept(Str(text?["where"]));
            var shown = WholeNumber(text?["limit"]) is { } limit ? kept.Take(limit).ToList() : kept;
            var line = TextIn(text?["row"], culture) ?? "";
            returned[name] = string.Join(Separator(text, culture), shown.Select(row => Fill(line, row)))
                + (shown.Count < kept.Count ? (TextIn(text?["more"], culture) ?? "")
                    .Replace("{more}", (kept.Count - shown.Count).ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal) : "");
        }
        return returned;
    }

    private static string Separator(JsonNode? text, string? culture) => text?["separator"] is { } said ? TextIn(said, culture) ?? "" : "; ";

    /// <summary>What two batches of rows return together: the numbers added, the texts one after the other, the first row of the first batch. Pure.</summary>
    public static Dictionary<string, string?> Together(JsonObject parameters, Dictionary<string, string?> sum, IReadOnlyDictionary<string, string?> part,
        string? culture = null)
    {
        foreach (var name in (parameters["counts"] as JsonObject ?? []).Select(c => c.Key).Append("count"))
            sum[name] = (int.Parse(sum[name]!, CultureInfo.InvariantCulture) + int.Parse(part[name]!, CultureInfo.InvariantCulture))
                .ToString(CultureInfo.InvariantCulture);
        foreach (var (name, text) in parameters["texts"] as JsonObject ?? [])
            sum[name] = string.Join(Separator(text, culture), new[] { sum[name], part[name] }.Where(t => !string.IsNullOrEmpty(t)));
        return sum;
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var p = invocation.Parameters!;
        Dictionary<string, string?>? returned = null;
        try
        {
            await foreach (var (rows, refused) in RowsInBatches.ReadAsync(scope.ServiceProvider, invocation, DefaultRows, ct))
            {
                if (refused is not null && !On(p["optional"])) return refused;
                var part = Returned(p, rows, invocation.Values, invocation.Culture);
                returned = returned is null ? part : Together(p, returned, part, invocation.Culture);
            }
            return ActionOutcome.Done(null, null, returned ?? Returned(p, [], invocation.Values, invocation.Culture));
        }
        catch (ExpressionException broken) { return BrokenConditions.Refused(scope.ServiceProvider, broken, Key, null); }   // a number nobody can trust
    }
}
