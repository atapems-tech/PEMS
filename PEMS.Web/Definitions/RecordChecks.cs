using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// record-checks, a data source that judges ONE record by a named list of checks: one row per check with its answer and its text. The page shows the rows, an
// action refuses by them (the step rows.read over this source, then a refusal of values.compute), so the list a user sees and the list that stops an action are
// one definition.
//   { "kind": "grid", "provider": "record-checks", "permission": "Module.View", "parameters": {
//       "recordType": "shop.order", "when": "record.state in ['open', 'held']",
//       "facts": [ { "as": "rule", "recordType": "shop.order-rule", "where": { "kind": "param:record.kind" } }, the first row (order, desc), readable as
//       facts.rule.<field>; facts.rule is null without one
//                  { "as": "late", "recordType": "shop.line", "count": true, "where": { "order": "param:id", "due": { "lt": "$today" } } }, a number
//                  { "as": "waiting", "source": "order-tasks", "args": { "id": "param:id" } } ], the first row (or the count) of another grid source, read as
//                  the user
//       "cases": [ { "key": "close", "title": { "fa", "en" }, "permission": "Order.Close", "when": "record.state == 'open'" } ], every check is asked once per
//       case, readable as case.key, case.holds
//       "checks": [ { "name": { "fa", "en" }, "category": "Required", "when": "facts.rule != null", "pass": "facts.late == 0",
//                     "passed": { "fa", "en" }, "failed": { "fa", "en": "{= facts.late} lines are late." } } ] } }
// The record is the filter id. Roots: record, facts, user (name, roles, employee, active) and case. A status or choice field of an adopted table is also there
// as the table keeps it: record['state.stored']. Facts run in order; the where of one may hold param:id, param:record.<field>, param:user.employee,
// param:case.<name> and param:facts.<name>.<field> of an earlier fact (a value that is not there finds no row). A fact is read whoever the reader is: the right
// to the record and the permission of the source decide. failed may be a list of { when, text }: the first that holds is the text. It fails closed: a condition
// that cannot be worked out counts as asked, a check that cannot be worked out as failed.
// Only the facts that a check, a condition or another asked fact names are read.
// A request may name a case (filter case): only that one is asked, also when its own "when" does not hold, and a record that is not there is refused, never
// passed. The record is then read under the permission of the case (when the source names none), so who may do the action is told by the checks without the
// right to list the records.
// "list" names another record-checks source whose record, facts, cases and checks this one uses. "summary": { "check": "{name}: {detail}", "line": "{case}:
// {details}", "join": "; ", "lines": "\n" } answers one row
// instead: id (the record), passed, failed (how many) and text (one line per case with failing checks; a check with "advisory": true never fails the record).
public sealed class RecordChecksProvider(IServiceScopeFactory scopes) : DefinitionHandler(ProviderKey), IGridDataProvider, IAccessGate<GridDataRequest>
{
    public const string ProviderKey = "record-checks";
    public const int MaxParts = 30;
    public static readonly IReadOnlyCollection<string> Roots = ["record", "facts", "user", "case"];
    private static readonly CatalogInputs Parameters = CatalogInputs.Of("source:record-checks"), FactInputs = CatalogInputs.Of("record-checks.fact"),
        CaseInputs = CatalogInputs.Of("record-checks.case"),
        CheckInputs = CatalogInputs.Of("record-checks.check"), SummaryInputs = CatalogInputs.Of("record-checks.summary");
    private static readonly Regex Name = new("^[a-z][A-Za-z0-9]{0,40}$", RegexOptions.Compiled), Worked = new(@"\{=([^{}]{1,400})\}", RegexOptions.Compiled);

    private static readonly AsyncLocal<int> Depth = new();   // a fact may read a source that reads checks again; a list that reads itself ends here

    public override IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        if (parameters is null) return [new("/checks", "required", "Def_Err_Required", "checks is required.")];
        var errors = new List<DefinitionFieldError>();
        errors.ExpectOnly(parameters, Parameters, "", "an input here");
        RecordAccess.CheckPermission(parameters[RecordAccess.Permission], "/permission", errors);
        if (parameters["list"] is { } listed) { if (!Slug.IsValid(Str(listed))) errors.WrongType("/list", "list is the key of a record-checks data source."); }
        else
        {
            RecordFields.CheckKey(parameters, errors);
            if (parameters["checks"] is null) errors.Required("/checks", "checks is a list of checks, or list names the source that has them.");
        }
        if (parameters["when"] is { } asked) CheckExpression(asked, "/when", errors);
        CheckFacts(ItemsOf(parameters, "facts", FactInputs, errors), errors);
        CheckCases(ItemsOf(parameters, "cases", CaseInputs, errors), errors);
        CheckChecks(ItemsOf(parameters, "checks", CheckInputs, errors), errors);
        errors.Expect(parameters["summary"], s => s is JsonObject, "/summary", "summary is { line, join, lines }.");
        errors.ExpectOnly(parameters["summary"] as JsonObject, SummaryInputs, "/summary", "an input here");
        return errors;
    }

    private static void CheckExpression(JsonNode? node, string at, List<DefinitionFieldError> errors)
        => errors.ExpectExpression(node, Roots, at, "An expression over record, facts, user and case is expected.", int.MaxValue);

    /// <summary>Checks a text in both languages and the expressions worked out in it.</summary>
    private static void CheckText(JsonNode? node, string at, List<DefinitionFieldError> errors)
    {
        DataSourceDefinitionKind.CheckLabel(node, at, errors);
        foreach (var part in (node as JsonObject ?? []).Select(l => Str(l.Value)).OfType<string>().SelectMany(l => Worked.Matches(l)))
            CheckExpression(JsonValue.Create(part.Groups[1].Value), at, errors);
    }

    /// <summary>The objects of the list <paramref name="key"/>, each with its place; none when the list is left out or is not one.</summary>
    private static List<(JsonObject Item, string At)> ItemsOf(JsonObject parameters, string key, CatalogInputs inputs, List<DefinitionFieldError> errors)
    {
        var items = new List<(JsonObject, string)>();
        if (parameters[key] is not { } node) return items;
        if (node is not JsonArray { Count: > 0 and <= MaxParts } list || list.Any(i => i is not JsonObject))
        {
            errors.WrongType("/" + key, $"{key} is a list of 1 to {MaxParts} objects.");
            return items;
        }
        for (var i = 0; i < list.Count; i++)
        {
            items.Add(((JsonObject)list[i]!, $"/{key}/{i}"));
            errors.ExpectOnly((JsonObject)list[i]!, inputs, $"/{key}/{i}", "an input here");
        }
        return items;
    }

    private static void CheckFacts(List<(JsonObject Item, string At)> facts, List<DefinitionFieldError> errors)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (fact, at) in facts)
        {
            if (Str(fact["as"]) is not { } name || !Name.IsMatch(name) || !names.Add(name))
                errors.WrongType(at + "/as", "as is the name of the fact, each once.");
            if (fact["count"] is { } count && !IsYesNo(count)) errors.WrongType(at + "/count", "count is true or false.");
            if (fact["source"] is not null)
            {
                RowsReadStep.CheckSource(fact, RowsReadStep.MaxRows, errors);
                if (fact["recordType"] is not null) errors.WrongType(at + "/recordType", "A fact reads a record type or a source, not both.");
                continue;
            }
            if (!RecordSql.IsTypeKey(Str(fact["recordType"])))
                errors.Required(at + "/recordType", "A fact names the record type or model it reads (recordType), or a source.");
            errors.ExpectWhere(fact["where"], at + "/where");
            if (fact["order"] is { } order && !RecordSql.IsName(Str(order))) errors.WrongType(at + "/order", "order is a field of the record type.");
        }
    }

    private static void CheckCases(List<(JsonObject Item, string At)> cases, List<DefinitionFieldError> errors)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (one, at) in cases)
        {
            if (Str(one["key"]) is not { } key || !RecordSql.IsName(key) || !names.Add(key))
                errors.WrongType(at + "/key", "key is the name of the case, each once.");
            if (one["title"] is { } title) DataSourceDefinitionKind.CheckLabel(title, at + "/title", errors);
            RecordAccess.CheckPermission(one["permission"], at + "/permission", errors);
            if (one["when"] is { } when) CheckExpression(when, at + "/when", errors);
        }
    }

    private static void CheckChecks(List<(JsonObject Item, string At)> checks, List<DefinitionFieldError> errors)
    {
        foreach (var (check, at) in checks)
        {
            DataSourceDefinitionKind.CheckLabel(check["name"], at + "/name", errors);
            if (check["when"] is { } when) CheckExpression(when, at + "/when", errors);
            CheckExpression(check["pass"], at + "/pass", errors);
            if (check["passed"] is { } passed) CheckText(passed, at + "/passed", errors);
            if (check["failed"] is not JsonArray { Count: > 0 } reasons) { CheckText(check["failed"], at + "/failed", errors); continue; }
            for (var i = 0; i < reasons.Count; i++)
            {
                if (reasons[i]?["when"] is { } holds) CheckExpression(holds, $"{at}/failed/{i}/when", errors);
                CheckText(reasons[i]?["text"], $"{at}/failed/{i}/text", errors);
            }
        }
    }

    /// <summary>One asked check: its place, its case, its answer and its text.</summary>
    public sealed record Answer(string? Case, string? CaseTitle, string Name, string? Category, bool Passed, string Detail, bool Advisory);

    private static bool Holds(JsonNode? when, ExpressionContext context, bool otherwise)
    {
        if (Str(when) is not { } source) return true;
        try { return ExpressionCompiler.Compile(source, Roots).EvaluateCondition(context); }
        catch (ExpressionException) { return otherwise; }
    }

    /// <summary>The checks of one case (or of the record, without cases) over what was read. Pure.</summary>
    public static IEnumerable<Answer> Ask(JsonArray? checks, JsonObject? one, IReadOnlyDictionary<string, object?> roots, CultureInfo culture, DateTime now)
    {
        var context = new ExpressionContext(roots, now);
        string Text(JsonNode? text) => text is null ? "" : RecordPosting.Message(text, roots).Resolve(culture);
        foreach (var check in (checks ?? []).OfType<JsonObject>())
        {
            if (!Holds(check["when"], context, true)) continue;
            var passed = Holds(check["pass"], context, false);
            var reason = check["failed"] is JsonArray reasons ? reasons.FirstOrDefault(r => Holds(r?["when"], context, true))?["text"] : check["failed"];
            yield return new Answer(Str(one?["key"]), one?["title"] is null ? null
                : Text(one["title"]), Text(check["name"]), Str(check["category"]), passed, Text(passed ? check["passed"] : reason),
                On(check["advisory"]));
        }
    }

    /// <summary>The one row of a <c>summary</c>. Pure.</summary>
    public static Dictionary<string, object?> Summary(int id, IReadOnlyList<Answer> answers, JsonObject shape)
    {
        var failed = answers.Where(a => !a.Passed && !a.Advisory).ToList();
        string Part(string name, string otherwise) => Str(shape[name]) ?? otherwise;
        var lines = failed.GroupBy(a => a.Case).Select(g => Part("line", "{details}").Replace("{case}", g.First().CaseTitle ?? g.Key, StringComparison.Ordinal)
            .Replace("{details}", string.Join(Part("join", "; "),
                g.Select(a => Part("check", "{detail}").Replace("{name}", a.Name, StringComparison.Ordinal)
                .Replace("{detail}", a.Detail, StringComparison.Ordinal))), StringComparison.Ordinal));
        return new(StringComparer.Ordinal) { ["id"] = id, ["passed"] = failed.Count == 0, ["failed"] = failed.Count,
            ["text"] = string.Join(Part("lines", "\n"), lines) };
    }

    /// <summary>The parameters with the ones of the source <c>list</c> names below them; null when that source is not one of this kind.</summary>
    private static async Task<JsonObject?> ShapeAsync(IServiceProvider services, IReadOnlyDictionary<string, string?> parameters, CancellationToken ct)
    {
        var own = new JsonObject();
        foreach (var (name, value) in parameters)
            own[name] = value is null ? null : value.StartsWith('{') || value.StartsWith('[') ? JsonNode.Parse(value) : JsonValue.Create(value);
        if (Str(own["list"]) is not { } list) return own;
        if (await services.GetRequiredService<IDefinitionStore>().GetPublishedAsync("data-source", list, "core", ct) is not { } published
            || JsonNode.Parse(published.PayloadJson) is not JsonObject root || Str(root["provider"]) != ProviderKey
                || root["parameters"] is not JsonObject shared) return null;
        foreach (var (name, value) in shared) if (!own.ContainsKey(name)) own[name] = value?.DeepClone();
        return own;
    }

    private static string? Asked(GridDataRequest request, string name)
        => request.Grid.Filters.FirstOrDefault(f => string.Equals(f.Field, name, StringComparison.OrdinalIgnoreCase))?.Value?.Trim() is { Length: > 0 } value
            ? value : null;

    /// <summary>The permission the record is read under: the one of the source, else the one of the case the request names. Pure.</summary>
    public static string? ReadUnder(JsonObject? shape, string? named)
        => Str(shape?[RecordAccess.Permission]) ?? (named is null ? null
            : Str((shape?["cases"] as JsonArray ?? []).OfType<JsonObject>().FirstOrDefault(c => Str(c["key"]) == named)?[RecordAccess.Permission]));

    /// <summary>The names of the facts something asks for: a check, the condition of the list or of a case, or a fact that is asked for itself. Pure.</summary>
    public static IReadOnlySet<string> Needed(IReadOnlyList<JsonObject> facts, params JsonNode?[] askers)
    {
        var needed = new HashSet<string>(StringComparer.Ordinal);
        var texts = string.Concat(askers.Select(a => a?.ToJsonString(Plain)));
        foreach (var fact in facts.Reverse())   // a fact names only facts before it
        {
            if (Str(fact["as"]) is not { } name || !Regex.IsMatch(texts, $@"\bfacts\.{name}\b")) continue;
            needed.Add(name);
            texts += fact.ToJsonString(Plain);
        }
        return needed;
    }

    private static readonly JsonSerializerOptions Plain = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static async Task<RecordType?> ReaderAsync(IServiceProvider services, JsonObject? shape, GridDataRequest request, CancellationToken ct)
        => await services.GetRequiredService<RecordTypeRegistry>().GetAsync(Str(shape?["recordType"]), ct) is { } type
            ? await RecordAccess.ReaderAsync(services, type, ReadUnder(shape, Asked(request, "case")), request.Roles, ct) : null;

    public async Task<bool> MayAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        return await ReaderAsync(scope.ServiceProvider, await ShapeAsync(scope.ServiceProvider, request.Parameters, ct), request, ct) is not null;
    }

    /// <summary>A row as the expressions read it: a date with its time as text, and a status or choice of an adopted table also as the table keeps
    /// it.</summary>
    private static Dictionary<string, object?> Shown(RecordType type, IReadOnlyDictionary<string, object?> row)
    {
        var shown = RecordPosting.Shown(row);
        foreach (var field in type.Fields.Where(f => f.Type is "status" or "choice"))
            shown[field.Name + ".stored"] = shown.GetValueOrDefault(field.Name) is { } value ? ModelAdoptions.WriteColumn(type, field.Name, value).Value : null;
        return shown;
    }

    private static string? Param(IReadOnlyDictionary<string, object?> roots, string name)
    {
        object? at = roots;
        foreach (var part in name.Split('.', 3)) at = (at as IReadOnlyDictionary<string, object?>)?.GetValueOrDefault(part);
        return at is null ? null : EntityJson.Show(at);
    }

    private static async Task<object?> FactAsync(IServiceProvider services, JsonObject fact, IReadOnlyDictionary<string, object?> roots,
        GridDataRequest request, CancellationToken ct)
    {
        var count = On(fact["count"]);
        string? Value(string name) => Param(roots, name);
        if (Str(fact["source"]) is { } source)
        {
            var given = (fact["args"] as JsonObject ?? []).Select(a => Str(a.Value) ?? "").Where(a => a.StartsWith("param:", StringComparison.Ordinal))
                .Select(a => a[6..].TrimEnd('?')).Distinct(StringComparer.Ordinal).ToDictionary(a => a, Value, StringComparer.Ordinal);
            if (RowsPipelineProvider.Filters(fact["args"] as JsonObject, given) is not { } filters) return count ? (object)0 : null;
            var rows = await RowsPipelineProvider.ReadAsync(services.GetRequiredService<DataSourceExecutor>(), source, filters, RowsReadStep.MaxRows,
                request.Culture, request.Roles, request.UserName, ct);
            return count ? (object)rows.Count : rows.FirstOrDefault();
        }
        if (await services.GetRequiredService<RecordTypeRegistry>().GetAsync(Str(fact["recordType"]), ct) is not { } found)
            throw new GridQueryException("A fact of the checks names an unknown record type.");
        if (found.Fixed && !await RecordAccess.CanReadAsync(services, found, request.Roles, ct)) return count ? 0 : null;
        var (type, db, parameters) = (RecordAccess.EveryRow(found), services.GetRequiredService<PEMSDbContext>(), new List<object?>());
        var filter = new RecordFilter(type, parameters);
        await filter.WhereAsync(services, fact["where"] as JsonObject, Value, request.UserName, ct);
        var from = $" FROM {RecordSql.Quoted(type.Key)}{filter.Sql}";
        if (count) return await RecordDb.CountAsync(db, $"SELECT COUNT(*){from};", parameters, ct);
        var (id, desc) = (RecordSql.Column(type, "id"), On(fact["desc"]) ? " DESC" : "");
        var order = Str(fact["order"]) is { } by && RecordFields.Of(type, by) is not null ? $"{RecordSql.Column(type, by)}{desc}, {id}{desc}" : id + desc;
        if (RecordLookups.Id(await RecordDb.ScalarAsync(db, $"SELECT TOP (1) {id}{from} ORDER BY {order};", parameters, ct)) is not { } first
            || await RecordFields.RowAsync(db, type, first, ct) is not { } row)
            return null;
        var shown = Shown(type, row);
        await RecordLookups.ApplyAsync(services, db, type, [shown], fact["lookups"]?.ToJsonString(), request.Roles, request.UserName, request.Culture, ct);
        return shown;
    }

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        if (Depth.Value >= RowsPipelineProvider.MaxDepth) throw new GridQueryException("The checks read themselves.");
        Depth.Value++;
        try { return await RowsAsync(request, ct); }
        finally { Depth.Value--; }
    }

    private async Task<(IReadOnlyList<object> Items, int Total)> RowsAsync(GridDataRequest request, CancellationToken ct)
    {
        var named = Asked(request, "case");
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var shape = await ShapeAsync(services, request.Parameters, ct) ?? throw new GridQueryException("The list of checks is not set up.");
        var type = await ReaderAsync(services, shape, request, ct) ?? throw new UnauthorizedAccessException();
        var db = services.GetRequiredService<PEMSDbContext>();
        if (RecordLookups.Id(Asked(request, "id")) is not { } id || !await RecordRowAccess.CanSeeAsync(db, type, id, request.Roles, request.UserName, ct)
            || await RecordFields.RowAsync(db, type, id, ct) is not { } row)
            return named is null ? ([], 0) : throw new GridQueryException("The record the checks are about no longer exists.");

        var user = await db.Users.AsNoTracking().Where(u => u.UserName == request.UserName).Select(u => new { u.EmployeeId, u.IsActive })
            .FirstOrDefaultAsync(ct);
        var roots = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["id"] = id, ["record"] = Shown(type, row), ["case"] = new Dictionary<string, object?>(StringComparer.Ordinal),
                ["facts"] = new Dictionary<string, object?>(StringComparer.Ordinal),
            ["user"] = new Dictionary<string, object?>(StringComparer.Ordinal) { ["name"] = request.UserName, ["roles"] = request.Roles.ToList(),
                ["employee"] = user?.EmployeeId, ["found"] = user is not null, ["active"] = user?.IsActive == true },
        };
        // a fact that reads the case is read for every case, the others once
        var (facts, checks, cases) = ((shape["facts"] as JsonArray ?? []).OfType<JsonObject>().ToList(), shape["checks"] as JsonArray,
            (shape["cases"] as JsonArray ?? []).OfType<JsonObject>().ToList());
        var needed = Needed(facts, checks, named is null ? shape["when"] : null, named is null ? shape["cases"] : null);
        facts.RemoveAll(f => !needed.Contains(Str(f["as"])!));
        var ofCase = OfCase(facts);
        async Task ReadAsync(bool perCase)
        {
            foreach (var fact in facts)
                if (Str(fact["as"]) is { } name && ofCase.Contains(name) == perCase)
                    ((Dictionary<string, object?>)roots["facts"]!)[name] = await FactAsync(services, fact, roots, request, ct);
        }

        var now = Clock.Now;
        ExpressionContext Context() => new(Seen(), now);
        Dictionary<string, object?> Seen() => Roots.ToDictionary(r => r, r => roots[r], StringComparer.Ordinal);
        if (named is not null && !cases.Any(c => Str(c["key"]) == named)) throw new GridQueryException($"The checks have no case '{named}'.");
        await ReadAsync(perCase: false);
        if (named is null && !Holds(shape["when"], Context(), true)) return ([], 0);

        var culture = CultureInfo.GetCultureInfo(request.Culture.StartsWith("fa", StringComparison.OrdinalIgnoreCase) ? "fa" : "en");
        var answers = new List<Answer>();
        if (cases.Count == 0) answers.AddRange(Ask(checks, null, Seen(), culture, now));
        foreach (var one in cases.Where(c => named is null || Str(c["key"]) == named))
        {
            if (named is null && !Holds(one["when"], Context(), true)) continue;
            var values = (one["values"] as JsonObject ?? []).ToDictionary(v => v.Key, v => (object?)Str(v.Value), StringComparer.Ordinal);
            values["key"] = Str(one["key"]);
            values["holds"] = Str(one["permission"]) is not { } permission
                || await services.GetRequiredService<IDefinitionAccess>().CanOpenAsync(permission, request.Roles, ct);
            roots["case"] = values;
            await ReadAsync(perCase: true);
            answers.AddRange(Ask(checks, one, Seen(), culture, now));
        }
        if (shape["summary"] is JsonObject summary) return ([Summary(id, answers, summary)], 1);
        return GridRows.Page(answers.Select(Row), request.Grid, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "id", "case" });
    }

    private static IDictionary<string, object?> Row(Answer a, int index) => new Dictionary<string, object?>(StringComparer.Ordinal)
    {
        ["id"] = index + 1, ["case"] = a.Case, ["caseTitle"] = a.CaseTitle, ["category"] = a.Category, ["name"] = a.Name, ["passed"] = a.Passed,
        ["detail"] = a.Detail, ["advisory"] = a.Advisory,
    };

    /// <summary>The names of the facts that read the case, themselves or through a fact before them.</summary>
    private static HashSet<string> OfCase(IEnumerable<JsonObject> facts)
    {
        var ofCase = new HashSet<string>(StringComparer.Ordinal);
        foreach (var fact in facts)
            if (fact.ToJsonString() is var text && (text.Contains("param:case.", StringComparison.Ordinal)
                || ofCase.Any(f => text.Contains($"param:facts.{f}.", StringComparison.Ordinal)))) ofCase.Add(Str(fact["as"])!);
        return ofCase;
    }
}
