using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (wave 2): two small grid sources of the record engine.
//
// record-pairs: every ordered pair of two different rows of a model, with whether a row of a pair model joins them: the cells of a matrix (which status may follow which).
//   { "kind": "grid", "provider": "record-pairs", "parameters": {
//       "recordType": "example.status", "where": { "work-space": "param:id", "is-active": true }, "sort": ["sort-order"], "label": "name",
//       "pair": { "recordType": "example.transition", "from": "from-status", "to": "to-status", "where": { "work-space": "param:id" } },
//       "id": "id" } }
//   Rows: from, fromLabel, to, toLabel, allowed ("true" | "false") and id (the request parameter named by "id", so a cell's action knows what the matrix belongs to).
//   The rows and the pair rows are read under their read right and row access; at most MaxRows rows (so MaxRows * (MaxRows - 1) cells).
//
// user-row: one row about the reader, for a page part that shows or offers something by who reads it.
//   { "kind": "grid", "provider": "user-row", "parameters": { "computed": [ { "name": "isAdmin", "expression": "hasRole('SystemAdmin')" },
//       { "name": "notice", "expression": "user.employee == null", "texts": { "true": { "fa": "...", "en": "..." } } } ] } }
//   The row has id 1 and the computed columns (RecordReadColumns: an expression over user, with texts). It reads no table.
//   SCRUM-1087: "employee": { "fullName": "{FirstName} {LastName}", "photoUrl": "{PhotoPath}" } adds texts made of the reader's own employee record (EmployeeFields), empty when the account
//   has none. Nobody else's record is ever read, so no permission is asked. computed may be left out then.

/// <summary>The cells of a matrix of pairs (see the head of the file).</summary>
public sealed class RecordPairsProvider(IServiceScopeFactory scopes) : IGridDataProvider, IAccessGate<GridDataRequest>
{
    public const int MaxRows = 40;
    public string Key => "record-pairs";
    public IReadOnlyCollection<string>? AllowedRoles => null;
    private static readonly CatalogInputs Properties = CatalogInputs.Of("source:record-pairs");

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        RecordFields.CheckKey(parameters, errors);
        if (parameters is null) return errors;
        foreach (var p in parameters) if (!Properties.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a parameter of record-pairs."));
        if (parameters["where"] is { } where && !RecordFilter.IsWhere(where)) errors.Add(new("/where", "wrong-type", "Def_Err_Type", RecordFilter.WhereShape));
        if (parameters["sort"] is { } sort && (sort is not JsonArray entries || entries.Count is 0 or > 5 || entries.Any(e => !(EntityJson.Str(e) is { } s && RecordSql.IsName(s.TrimStart('-'))))))
            errors.Add(new("/sort", "wrong-type", "Def_Err_Type", "sort is a list of 1 to 5 field names (a leading - for descending)."));
        if (!RecordSql.IsName(EntityJson.Str(parameters["label"]))) errors.Add(new("/label", "required", "Def_Err_Required", "label names the field that labels a row and a column."));
        if (parameters["pair"] is not JsonObject pair || !RecordSql.IsTypeKey(EntityJson.Str(pair["recordType"])) || !RecordSql.IsName(EntityJson.Str(pair["from"])) || !RecordSql.IsName(EntityJson.Str(pair["to"]))
            || pair.Any(p => !CatalogInputs.Of("source:record-pairs.pair").Contains(p.Key)) || pair["where"] is { } pw && !RecordFilter.IsWhere(pw))
            errors.Add(new("/pair", "required", "Def_Err_Required", "pair is { recordType, from, to, where }: the model whose rows join two rows, and its two lookups."));
        if (parameters["id"] is { } id && !RecordSql.IsName(EntityJson.Str(id))) errors.Add(new("/id", "wrong-type", "Def_Err_Type", "id names the request parameter each cell carries as its id."));
        return errors;
    }

    /// <summary>Every ordered pair of two different rows, in the order of the rows; <paramref name="joined"/> holds the pairs a pair row joins.</summary>
    public static List<Dictionary<string, object?>> Cells(IReadOnlyList<(int Id, string Label)> rows, IReadOnlySet<(int From, int To)> joined, object? id)
        => rows.SelectMany(from => rows.Where(to => to.Id != from.Id).Select(to => new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["id"] = id, ["from"] = from.Id.ToString(CultureInfo.InvariantCulture), ["fromLabel"] = from.Label, ["to"] = to.Id.ToString(CultureInfo.InvariantCulture), ["toLabel"] = to.Label,
            ["allowed"] = joined.Contains((from.Id, to.Id)) ? "true" : "false",
        })).ToList();

    public async Task<bool> MayAsync(GridDataRequest request, CancellationToken ct) => await RecordAccess.MayReadAsync(scopes, request.Parameters, request.Roles, ct);

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var (gated, may) = await RecordAccess.ReadGateAsync(services, request.Parameters, request.Roles, ct);
        var type = gated ?? throw new GridQueryException("unknown record type");
        if (!may) throw new UnauthorizedAccessException();
        string? Asked(string name) => request.Grid.Filters.FirstOrDefault(f => f.Op is "eq" or "" && string.Equals(f.Field, name, StringComparison.OrdinalIgnoreCase))?.Value ?? request.Query?.GetValueOrDefault(name);
        JsonObject? Json(string key) => request.Parameters.GetValueOrDefault(key) is { } text ? JsonNode.Parse(text) as JsonObject : null;
        var db = services.GetRequiredService<PEMSDbContext>();
        var label = request.Parameters.GetValueOrDefault("label") ?? "";
        if (RecordFields.Of(type, label) is null) throw new GridQueryException("unknown label field");

        var parameters = new List<object?>();
        var filter = new RecordFilter(type, parameters);
        RecordRowAccess.Apply(filter, type, request.Roles, request.UserName);
        filter.Fixed(await RecordWhere.PrepareAsync(services, filter, type, Json("where"), Asked, ct), request.UserName);
        var sort = request.Parameters.GetValueOrDefault("sort") is { } sortText ? JsonNode.Parse(sortText) as JsonArray : null;
        var shown = type.HiddenFrom(request.Roles).Contains(label) ? "NULL" : RecordFields.Shown(type, label, request.Culture);
        var sql = $"SELECT TOP ({MaxRows.ToString(CultureInfo.InvariantCulture)}) {RecordSql.Sys(type, "id")}, {shown} FROM {RecordSql.Quoted(type.Key)}{filter.Sql} ORDER BY {RecordObjectProvider.OrderSql(type, sort, filter, request.Culture)};";
        var rows = (await RecordDb.RowsAsync(db, sql, parameters, ["id", "label"], ct))
            .Select(r => (Id: RecordLookups.Id(r["id"]), Label: EntityJson.Show(RecordValues.Shown(r["label"])))).Where(r => r.Id is not null).Select(r => (r.Id!.Value, r.Label)).ToList();
        if (rows.Count < 2) return ([], 0);

        var joined = new HashSet<(int, int)>();
        var pair = Json("pair")!;
        var pairs = await services.GetRequiredService<RecordTypeRegistry>().GetAsync(EntityJson.Str(pair["recordType"]), ct);
        var from = EntityJson.Str(pair["from"]) ?? ""; var to = EntityJson.Str(pair["to"]) ?? "";
        if (pairs is not null && RecordFields.Of(pairs, from) is not null && RecordFields.Of(pairs, to) is not null && await RecordAccess.CanReadAsync(services, pairs, request.Roles, ct))
        {
            pairs = await RecordRowAccess.BindAsync(services, pairs, request.Roles, ct);
            var pairParameters = new List<object?>();
            var pairFilter = new RecordFilter(pairs, pairParameters);
            RecordRowAccess.Apply(pairFilter, pairs, request.Roles, request.UserName);
            pairFilter.Fixed(await RecordWhere.PrepareAsync(services, pairFilter, pairs, pair["where"] as JsonObject, Asked, ct), request.UserName);
            pairFilter.Add($"{RecordSql.Column(pairs, from)} IN ({string.Join(", ", rows.Select(r => pairFilter.Param(r.Item1)))})");
            foreach (var row in await RecordDb.RowsAsync(db, $"SELECT {RecordSql.Column(pairs, from)}, {RecordSql.Column(pairs, to)} FROM {RecordSql.Quoted(pairs.Key)}{pairFilter.Sql};", pairParameters, ["from", "to"], ct))
                if (RecordLookups.Id(row["from"]) is { } f && RecordLookups.Id(row["to"]) is { } t) joined.Add((f, t));
        }
        var id = request.Parameters.GetValueOrDefault("id") is { } idName && int.TryParse(Asked(idName), NumberStyles.None, CultureInfo.InvariantCulture, out var asked) ? (object)asked : null;
        var cells = Cells(rows, joined, id);
        return (cells.Cast<object>().ToList(), cells.Count);
    }
}

/// <summary>One row about the reader (see the head of the file).</summary>
public sealed class UserRowProvider(IServiceScopeFactory scopes) : IGridDataProvider
{
    /// <summary>What a reader may see of their own employee record here.</summary>
    public static readonly IReadOnlyList<string> EmployeeFields = ["PersonnelCode", "FirstName", "LastName", "Position", "Email", "Phone", "PhotoPath", "SignaturePath"];
    private static readonly CatalogInputs Inputs = CatalogInputs.Of("source:user-row");
    private static readonly System.Text.RegularExpressions.Regex Slot = new(@"\{([A-Za-z]+)\}"), Column = new("^[A-Za-z][A-Za-z0-9]{0,60}$");

    /// <summary>The texts of the reader's own employee record; every one is empty without a record. Pure.</summary>
    public static Dictionary<string, object?> OfEmployee(JsonObject texts, PEMS.Domain.Entities.Employee? employee)
        => texts.ToDictionary(t => t.Key, t => (object?)(employee is null ? "" : Slot.Replace(EntityJson.Str(t.Value) ?? "",
            m => EmployeeFields.Contains(m.Groups[1].Value) ? Convert.ToString(typeof(PEMS.Domain.Entities.Employee).GetProperty(m.Groups[1].Value)?.GetValue(employee), CultureInfo.InvariantCulture) ?? "" : "").Trim()), StringComparer.Ordinal);

    public string Key => "user-row";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        foreach (var name in Inputs.Unknown(parameters ?? [])) errors.Add(new("/" + name, "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not a parameter of user-row."));
        if (parameters?["employee"] is { } own)
        {
            if (own is not JsonObject { Count: > 0 and <= 20 } texts || texts.Any(t => !RecordSql.IsName(t.Key) && !Column.IsMatch(t.Key) || EntityJson.Str(t.Value) is not { Length: > 0 and <= 300 }))
                errors.Add(new("/employee", "wrong-type", "Def_Err_Type", "employee maps a column to a text with {Property} of the reader's employee record in it."));
            else foreach (var (name, text) in texts)
                foreach (var asked in Slot.Matches(EntityJson.Str(text)!).Select(m => m.Groups[1].Value).Where(f => !EmployeeFields.Contains(f)))
                    errors.Add(new("/employee/" + name, "unknown-field", "Def_Err_UnknownField", $"'{asked}' is not one of {string.Join(", ", EmployeeFields)}."));
        }
        if (parameters?["computed"] is null && parameters?["employee"] is not null) return errors;
        if (parameters?["computed"] is not JsonArray computed || computed.Count == 0) errors.Add(new("/computed", "required", "Def_Err_Required", "computed is the list of the row's columns: { name, expression over user, texts }."));
        else
        {
            RecordReadColumns.Check(new JsonObject { ["computed"] = computed.DeepClone() }, [], errors);
            if (computed.OfType<JsonObject>().Any(c => c["gate"] is not null)) errors.Add(new("/computed", "wrong-type", "Def_Err_Type", "A column of user-row is an expression; it has no row to ask a gate for."));
        }
        return errors;
    }

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var computed = request.Parameters.GetValueOrDefault("computed") is { } text ? JsonNode.Parse(text) as JsonArray : null;
        var row = new Dictionary<string, object?>(StringComparer.Ordinal) { ["id"] = 1 };
        var expressions = (computed ?? []).OfType<JsonObject>().Select(c => EntityJson.Str(c["expression"])).OfType<string>().ToList();
        var asked = expressions.SelectMany(x => PEMS.Application.Expressions.ExpressionCompiler.TryCompile(x, out var e, out _, RecordReadColumns.Roots) ? e!.Permissions : []).Distinct(StringComparer.Ordinal).ToList();
        var permissions = new List<string>();
        foreach (var permission in asked) if (await services.GetRequiredService<IDefinitionAccess>().CanOpenAsync(permission, request.Roles, ct)) permissions.Add(permission);
        var user = await RecordReadColumns.UserAsync(services.GetRequiredService<PEMSDbContext>(), request.UserName, request.Roles, expressions, ct);
        RecordReadColumns.FillComputed([row], computed, user, permissions, DateTime.Now, request.Culture, RecordReadColumns.SiteOf(services));
        if (request.Parameters.GetValueOrDefault("employee") is { } own && JsonNode.Parse(own) is JsonObject texts)
        {
            var mine = SignedInUser.From(services, request.UserName).EmployeeId;
            var employee = mine is { } id ? await services.GetRequiredService<PEMSDbContext>().Employees.AsNoTracking().FirstOrDefaultAsync(e => e.EmployeeId == id, ct) : null;
            foreach (var (name, value) in OfEmployee(texts, employee)) row[name] = value;
        }
        return ([row], 1);
    }
}
