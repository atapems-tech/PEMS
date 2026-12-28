using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// Two small grid sources of the record engine. record-pairs: every ordered pair of two different rows of a model, with whether a row of a pair model joins
// them: the cells of a matrix (which status may follow which). { "kind": "grid", "provider": "record-pairs", "parameters": { "recordType": "example.status",
// "where": { "work-space": "param:id", "is-active": true }, "sort": ["sort-order"], "label": "name", "pair": { "recordType": "example.transition", "from":
// "from-status", "to": "to-status", "where": { "work-space": "param:id" } }, "id": "id" } } Rows.

/// <summary>The cells of a matrix of pairs (see the head of the file).</summary>
public sealed class RecordPairsProvider(IServiceScopeFactory scopes) : DefinitionHandler("record-pairs"), IGridDataProvider, IAccessGate<GridDataRequest>
{
    public const int MaxRows = 40;

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        RecordFields.CheckKey(parameters, errors);
        if (parameters is null) return;
        errors.ExpectWhere(parameters["where"], "/where");
        if (parameters["sort"] is { } sort
            && (sort is not JsonArray entries || entries.Count is 0 or > 5 || entries.Any(e => !(Str(e) is { } s && RecordSql.IsName(s.TrimStart('-'))))))
            errors.WrongType("/sort", "sort is a list of 1 to 5 field names (a leading - for descending).");
        if (!RecordSql.IsName(Str(parameters["label"]))) errors.Required("/label", "label names the field that labels a row and a column.");
        if (parameters["pair"] is not JsonObject pair || !RecordSql.IsTypeKey(Str(pair["recordType"])) || !RecordSql.IsName(Str(pair["from"]))
            || !RecordSql.IsName(Str(pair["to"]))
            || CatalogInputs.Of("source:record-pairs.pair").Unknown(pair).Any() || pair["where"] is { } pw && !RecordFilter.IsWhere(pw))
            errors.Required("/pair", "pair is { recordType, from, to, where }: the model whose rows join two rows, and its two lookups.");
        if (parameters["id"] is { } id && !RecordSql.IsName(Str(id)))
            errors.WrongType("/id", "id names the request parameter each cell carries as its id.");
    }

    /// <summary>Every ordered pair of two different rows, in the order of the rows; <paramref name="joined"/> holds the pairs a pair row joins.</summary>
    public static List<Dictionary<string, object?>> Cells(IReadOnlyList<(int Id, string Label)> rows, IReadOnlySet<(int From, int To)> joined, object? id)
        => rows.SelectMany(from => rows.Where(to => to.Id != from.Id).Select(to => new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["id"] = id, ["from"] = from.Id.ToString(CultureInfo.InvariantCulture), ["fromLabel"] = from.Label,
                ["to"] = to.Id.ToString(CultureInfo.InvariantCulture), ["toLabel"] = to.Label,
            ["allowed"] = joined.Contains((from.Id, to.Id)) ? "true" : "false",
        })).ToList();

    public async Task<bool> MayAsync(GridDataRequest request, CancellationToken ct)
        => await RecordAccess.MayReadAsync(scopes, request.Parameters, request.Roles, ct);

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var type = (await RecordAccess.ReadGateAsync(services, request.Parameters, request.Roles, ct)).Readable();
        JsonObject? Json(string key) => request.Parameters.Json(key) as JsonObject;
        var db = services.GetRequiredService<PEMSDbContext>();
        var label = request.Parameters.GetValueOrDefault("label") ?? "";
        if (RecordFields.Of(type, label) is null) throw new GridQueryException("unknown label field");

        var parameters = new List<object?>();
        var filter = new RecordFilter(type, parameters);
        RecordRowAccess.Apply(filter, type, request.Roles, request.UserName);
        await filter.WhereAsync(services, Json("where"), request.Asked, request.UserName, ct);
        var sort = request.Parameters.Json("sort") as JsonArray;
        var shown = type.HiddenFrom(request.Roles).Contains(label) ? "NULL" : RecordFields.Shown(type, label, request.Culture);
        var sql = $"SELECT TOP ({MaxRows.ToString(CultureInfo.InvariantCulture)}) {RecordSql.Column(type, "id")}, {shown} FROM "
            + $"{RecordSql.Quoted(type.Key)}{filter.Sql} ORDER BY {RecordObjectProvider.OrderSql(type, sort, filter, request.Culture)};";
        var rows = (await RecordDb.RowsAsync(db, sql, parameters, ["id", "label"], ct))
            .Select(r => (Id: RecordLookups.Id(r["id"]), Label: EntityJson.Show(RecordValues.Shown(r["label"])))).Where(r => r.Id is not null)
                .Select(r => (r.Id!.Value, r.Label)).ToList();
        if (rows.Count < 2) return ([], 0);

        var pair = Json("pair")!;
        var pairs = await services.GetRequiredService<RecordTypeRegistry>().GetAsync(Str(pair["recordType"]), ct);
        var joined = pairs is null ? [] : await JoinedAsync(services, db, pairs, pair, rows.Select(r => r.Item1), request, ct);
        var id = request.Parameters.GetValueOrDefault("id") is { } idName && RecordLookups.Id(request.Asked(idName)) is { } asked ? (object)asked : null;
        var cells = Cells(rows, joined, id);
        return (cells.Cast<object>().ToList(), cells.Count);
    }

    // the pairs of the model that joins the rows, as the reader sees them; none when it is not set up or not readable
    private static async Task<HashSet<(int, int)>> JoinedAsync(IServiceProvider services, PEMSDbContext db, RecordType pairs, JsonObject pair,
        IEnumerable<int> ids, GridDataRequest request, CancellationToken ct)
    {
        var joined = new HashSet<(int, int)>();
        var from = Str(pair["from"]) ?? ""; var to = Str(pair["to"]) ?? "";
        if (RecordFields.Of(pairs, from) is null || RecordFields.Of(pairs, to) is null || !await RecordAccess.CanReadAsync(services, pairs, request.Roles, ct))
            return joined;
        pairs = await RecordRowAccess.BindAsync(services, pairs, request.Roles, ct);
        var parameters = new List<object?>();
        var filter = new RecordFilter(pairs, parameters);
        RecordRowAccess.Apply(filter, pairs, request.Roles, request.UserName);
        await filter.WhereAsync(services, pair["where"] as JsonObject, request.Asked, request.UserName, ct);
        filter.Add($"{RecordSql.Column(pairs, from)} IN ({string.Join(", ", ids.Select(id => filter.Param(id)))})");
        foreach (var row in await RecordDb.RowsAsync(db,
            $"SELECT {RecordSql.Column(pairs, from)}, {RecordSql.Column(pairs, to)} FROM {RecordSql.Quoted(pairs.Key)}{filter.Sql};", parameters,
            ["from", "to"], ct))
            if (RecordLookups.Id(row["from"]) is { } f && RecordLookups.Id(row["to"]) is { } t) joined.Add((f, t));
        return joined;
    }
}

/// <summary>One row about the reader (see the head of the file).</summary>
public sealed class UserRowProvider(IServiceScopeFactory scopes) : DefinitionHandler("user-row"), IGridDataProvider
{
    /// <summary>What a reader may see of their own employee record here.</summary>
    public static readonly IReadOnlyList<string> EmployeeFields = ["PersonnelCode", "FirstName", "LastName", "Position", "Email", "Phone", "PhotoPath",
        "SignaturePath"];
    private static readonly System.Text.RegularExpressions.Regex Slot = new(@"\{([A-Za-z]+)\}"), Column = new("^[A-Za-z][A-Za-z0-9]{0,60}$");

    /// <summary>The texts of the reader's own employee record; every one is empty without a record. Pure.</summary>
    public static Dictionary<string, object?> OfEmployee(JsonObject texts, PEMS.Domain.Entities.Employee? employee)
        => texts.ToDictionary(t => t.Key, t => (object?)(employee is null ? "" : Slot.Replace(Str(t.Value) ?? "",
            m => EmployeeFields.Contains(m.Groups[1].Value)
                ? Convert.ToString(typeof(PEMS.Domain.Entities.Employee).GetProperty(m.Groups[1].Value)?.GetValue(employee), CultureInfo.InvariantCulture)
                ?? "" : "").Trim()), StringComparer.Ordinal);

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (parameters?["employee"] is { } own)
        {
            if (own is not JsonObject { Count: > 0 and <= 20 } texts
                || texts.Any(t => !RecordSql.IsName(t.Key) && !Column.IsMatch(t.Key) || Str(t.Value) is not { Length: > 0 and <= 300 }))
                errors.WrongType("/employee", "employee maps a column to a text with {Property} of the reader's employee record in it.");
            else foreach (var (name, text) in texts)
                foreach (var asked in Slot.Matches(Str(text)!).Select(m => m.Groups[1].Value).Where(f => !EmployeeFields.Contains(f)))
                    errors.UnknownField("/employee/" + name, $"'{asked}' is not one of {string.Join(", ", EmployeeFields)}.");
        }
        if (parameters?["computed"] is null && parameters?["employee"] is not null) return;
        if (parameters?["computed"] is not JsonArray computed || computed.Count == 0)
            errors.Required("/computed", "computed is the list of the row's columns: { name, expression over user, texts }.");
        else
        {
            RecordReadColumns.Check(new JsonObject { ["computed"] = computed.DeepClone() }, [], errors);
            if (computed.OfType<JsonObject>().Any(c => c["gate"] is not null))
                errors.WrongType("/computed", "A column of user-row is an expression; it has no row to ask a gate for.");
        }
    }

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var computed = request.Parameters.Json("computed") as JsonArray;
        var row = new Dictionary<string, object?>(StringComparer.Ordinal) { ["id"] = 1 };
        var expressions = (computed ?? []).OfType<JsonObject>().Select(c => Str(c["expression"])).OfType<string>().ToList();
        var asked = expressions.SelectMany(x => PEMS.Application.Expressions.ExpressionCompiler.TryCompile(x, out var e, out _, RecordReadColumns.Roots)
            ? e!.Permissions : []).Distinct(StringComparer.Ordinal).ToList();
        var permissions = new List<string>();
        foreach (var permission in asked)
            if (await services.GetRequiredService<IDefinitionAccess>().CanOpenAsync(permission, request.Roles, ct)) permissions.Add(permission);
        var user = await RecordReadColumns.UserAsync(services.GetRequiredService<PEMSDbContext>(), request.UserName, request.Roles, expressions, ct);
        RecordReadColumns.FillComputed([row], computed, user, permissions, Clock.Now, request.Culture, RecordReadColumns.SiteOf(services));
        if (request.Parameters.GetValueOrDefault("employee") is { } own && JsonNode.Parse(own) is JsonObject texts)
        {
            var mine = SignedInUser.From(services, request.UserName).EmployeeId;
            var employee = mine is { } id ? await services.GetRequiredService<PEMSDbContext>().Employees.AsNoTracking()
                .FirstOrDefaultAsync(e => e.EmployeeId == id, ct) : null;
            foreach (var (name, value) in OfEmployee(texts, employee)) row[name] = value;
        }
        return ([row], 1);
    }
}
