using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>The options of a field from a record type: <c>{ "kind": "provider", "provider": "record-options", "parameters": { "recordType": "tool-loans-tool-category", "value": "id", "label": "title",
/// "activeOnly": true, "where": { } } }</c>. <c>value</c> defaults to <c>id</c>, <c>label</c> to the record type's title field; inactive rows are left out unless <c>activeOnly</c> is false.
/// SCRUM-1250 (wave 2, P7): <c>label</c> and <c>value</c> may be templates over the row's fields (<c>"{name} ({state})"</c>; <c>"{module}|{category}"</c> gives a composite value), <c>first</c>
/// puts fixed options before the rows and <c>exclude</c> leaves out the rows that have a row of another model (<see cref="OptionInputs"/>), and <c>"distinct": true</c> gives one option per
/// distinct value and label. SCRUM-1350: <c>"permission": "Module.Action"</c> names the permission the rows are read under in place of the model's row access (as the step <c>record.read</c>), so a
/// form of another module offers them and the model itself opens to nobody new.</summary>
public sealed class RecordOptionsProvider(IServiceScopeFactory scopes) : IDataSourceProvider, IAccessGate<DataSourceRequest>
{
    public async Task<bool> MayAsync(DataSourceRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        return (await RecordChoicesOf.GateAsync(scope.ServiceProvider, request.Parameters, request.Roles, ct)).May;   // SCRUM-1283
    }

    public const int MaxOptions = 2000;
    public bool Searches(IReadOnlyDictionary<string, string?> parameters) => OptionSearch.InDatabase(parameters);   // SCRUM-1384
    public string Key => "record-options";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        RecordFields.CheckKey(parameters, errors);
        OptionInputs.CheckOrder(parameters, errors);   // SCRUM-1009: order, the field that orders the options (for example sortOrder)
        foreach (var k in new[] { "value", "label" })
            if (parameters?[k] is { } n && !RecordSql.IsName(EntityJson.Str(n))
                && !(EntityLabel.IsTemplate(EntityJson.Str(n)) && RecordLookups.IsLabel(EntityJson.Str(n)) && RecordLookups.Names(EntityJson.Str(n)!).All(RecordSql.IsName)))   // SCRUM-1250 (wave 2, P7)
                errors.Add(new("/" + k, "invalid-name", "Def_Err_Key", $"parameters.{k} is a field name, or a template of field names such as \"{{name}} ({{state}})\"."));
        errors.Expect(parameters?["activeOnly"], IsYesNo, "/activeOnly", "activeOnly is true or false.");
        RecordFilter.CheckWhere(parameters, errors);
        if (parameters?["limit"] is { } limit && WholeNumber(limit) is not (>= 1 and <= MaxOptions)) errors.Add(new("/limit", "out-of-range", "Def_Err_Range", $"limit is a number from 1 to {MaxOptions}."));   // SCRUM-1069
        RecordAccess.CheckPermission(parameters?[RecordAccess.Permission], "/permission", errors);   // SCRUM-1364
        // SCRUM-1250 (wave 2, P7)
        OptionInputs.CheckFirst(parameters, errors);
        OptionInputs.CheckExclude(parameters, errors);
        if (parameters?["exclude"] is not null && (parameters["where"] as JsonObject)?[RecordWhere.NotExists] is not null)
            errors.Add(new("/exclude", "overlap", "Def_Err_Overlap", "A source has an exclude or a notExists in its where, not both."));
        errors.Expect(parameters?["distinct"], IsYesNo, "/distinct", "distinct is true or false.");
        RecordLookupPaths.CheckOptions(parameters, errors);   // SCRUM-1250 (ERP round 1): options labelled by their path in a tree model
        RecordKeptOption.Check(parameters, errors);   // SCRUM-1398
        RecordChoicesOf.Check(parameters, errors);
        RecordOptionRows.Check(parameters, errors);   // SCRUM-1350: more than the usual 2000 options
        return errors;
    }

    /// <summary>SCRUM-1250 (wave 2, P7): the fields a value or a label reads: itself, or the placeholders of a template.</summary>
    public static IReadOnlyList<string> Reads(string valueOrLabel) => RecordLookups.Names(valueOrLabel);

    /// <summary>SCRUM-1250 (wave 2, P7): the where of the request with its <c>exclude</c> as the <c>notExists</c> it stands for.</summary>
    public static JsonObject? WhereOf(IReadOnlyDictionary<string, string?> parameters)
    {
        var where = parameters.Json("where") as JsonObject;
        if (parameters.Json("exclude") is not JsonObject excluded) return where;
        where ??= [];
        where[RecordWhere.NotExists] = excluded;
        return where;
    }

    /// <summary>
    /// SCRUM-1250 (wave 2, P7): the read of the options: the columns the value and the label read (<paramref name="columns"/>, each a field or NULL for one hidden from the reader), the
    /// rows of <paramref name="filterSql"/>, in the order field's order, then the label's, then the id's; <paramref name="distinct"/> reads each set of values once (its order is then
    /// the order field when the options read it, and the columns).
    /// </summary>
    public static string OptionsSql(RecordType type, IReadOnlyList<string> columns, string filterSql, IReadOnlyList<(string Column, bool Descending)> order, IReadOnlyList<string> labelColumns, bool distinct, int limit = MaxOptions)
    {
        // the database takes a column once in an order; a distinct read orders by what it selects only
        var ordered = order.Where(o => !distinct || columns.Contains(o.Column, StringComparer.Ordinal)).Concat(labelColumns.Concat(distinct ? columns : [RecordSql.Sys(type, "id")]).Select(c => (Column: c, Descending: false)))
            .Where(o => o.Column != "NULL").DistinctBy(o => o.Column, StringComparer.Ordinal).Select(o => o.Column + (o.Descending ? " DESC" : ""));
        return $"SELECT {(distinct ? "DISTINCT " : "")}TOP ({limit}) {string.Join(", ", columns)} FROM {RecordSql.Quoted(type.Key)}{filterSql} ORDER BY {string.Join(", ", ordered)};";
    }

    /// <summary>SCRUM-1250 (wave 2, P7): one option of a read row: a template label drops its empty parts (as a lookup label), a template value keeps every part where it stands (a composite key).</summary>
    public static FieldOption Option(string value, string label, IReadOnlyDictionary<string, object?> row)
        => new()
        {
            Value = EntityLabel.IsTemplate(value)
                ? RecordLookups.Names(value).Aggregate(value, (text, name) => text.Replace("{" + name + "}", EntityJson.Show(row.GetValueOrDefault(name)), StringComparison.Ordinal))
                : EntityJson.Show(row.GetValueOrDefault(value)),
            Label = TranslatableText.Literal(EntityLabel.IsTemplate(label) ? RecordLookups.Compose(label, n => row.GetValueOrDefault(n)) ?? "" : EntityJson.Show(row.GetValueOrDefault(label))),
        };

    public async Task<IReadOnlyList<FieldOption>> LoadAsync(DataSourceRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var options = await ReadAsync(scope.ServiceProvider, request, ct);
        if (!request.Parameters.ContainsKey(RecordKeptOption.Key)) return options;
        return await RecordKeptOption.AddAsync(scope.ServiceProvider, scope.ServiceProvider.GetRequiredService<PEMSDbContext>(), request, options, OneAsync, ct);

        // SCRUM-1398: the option of one value, whatever the conditions of the source
        Task<IReadOnlyList<FieldOption>> OneAsync(string value)
        {
            var one = request.Parameters.Where(p => p.Key is "recordType" or "value" or "label" or RecordAccess.Permission).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
            one["activeOnly"] = "false";
            one["where"] = new JsonObject { [request.Parameters.GetValueOrDefault("value") ?? "id"] = value }.ToJsonString();
            return ReadAsync(scope.ServiceProvider, request with { Parameters = one, Search = null }, ct);
        }
    }

    private static async Task<IReadOnlyList<FieldOption>> ReadAsync(IServiceProvider services, DataSourceRequest request, CancellationToken ct)
    {
        var (type, may) = await RecordChoicesOf.GateAsync(services, request.Parameters, request.Roles, ct);   // SCRUM-1283: the gate MayAsync asks
        if (type is null) throw new InvalidOperationException("unknown record type");
        if (!may) return [];
        var value = request.Parameters.GetValueOrDefault("value") ?? "id";
        var label = request.Parameters.GetValueOrDefault("label") ?? type.TitleField ?? "id";
        var order = OptionInputs.Order(request.Parameters.GetValueOrDefault("order"));
        var limit = int.TryParse(request.Parameters.GetValueOrDefault("limit"), out var most) ? Math.Clamp(most, 1, MaxOptions) : RecordOptionRows.Of(request.Parameters);
        if (RecordFields.Unknown(type, Reads(value).Concat(Reads(label)).Concat(order.Select(o => o.Field))) is { } unknown) throw new InvalidOperationException($"'{unknown}' is not a field of {type.Key}.");
        // SCRUM-1263: a value field the reader may not read gives no options; a hidden label or order falls back to the id
        var hidden = type.HiddenFrom(request.Roles);
        if (Reads(value).Any(hidden.Contains)) return [];
        if (hidden.Contains(label)) label = "id";
        var orderColumns = order.Where(o => !hidden.Contains(o.Field)).Select(o => (RecordSql.Column(type, o.Field), o.Descending)).ToList();
        var first = request.Parameters.GetValueOrDefault("first");
        var parameters = new List<object?>();
        var filter = new RecordFilter(type, parameters);
        RecordRowAccess.Apply(filter, type, request.Roles, request.UserName);   // SCRUM-1005
        if (request.Parameters.GetValueOrDefault("activeOnly") is not "false") filter.Add(RecordSql.Sys(type, "isActive") + " = 1");
        filter.Fixed(await RecordWhere.PrepareAsync(services, filter, type, WhereOf(request.Parameters),
            name => request.Query?.GetValueOrDefault(name), ct), request.UserName);   // SCRUM-1250 (P8): the parameters of the request; (wave 2, P7): exclude
        var db = services.GetRequiredService<PEMSDbContext>();
        var distinct = request.Parameters.GetValueOrDefault("distinct") is "true";
        if (request.Search is { } search)   // SCRUM-1384
        {
            limit = search.Narrow(filter, type, value, Reads(label).Where(n => !hidden.Contains(n)).Select(n => RecordFields.Shown(type, n, request.Culture)).ToList());
            if (request.Parameters.Json(RecordLookupPaths.Property) is { } asPath && RecordLookupPaths.IsPath(asPath) && RecordLookupPaths.ParentOf(type) is not null)
                return await RecordLookupPaths.FoundAsync(services, db, type, asPath, value, label, filter.Sql, parameters, request, limit, ct);
        }
        // SCRUM-1250 (ERP round 1): the options of a tree model labelled by their path among the options read, in the order of the path
        if (request.Parameters.Json(RecordLookupPaths.Property) is { } path && RecordLookupPaths.IsPath(path) && RecordLookupPaths.ParentOf(type) is { } treeParent)
            return OptionInputs.WithFirst(first, await RecordLookupPaths.OptionsAsync(db, type, treeParent, value, label, filter.Sql, parameters, path, request.Culture, limit, ct));
        if (EntityLabel.IsTemplate(value) || EntityLabel.IsTemplate(label) || distinct)
        {
            // SCRUM-1250 (wave 2, P7): every field the value and the label read, once; the label's fields as a Persian reader sees them, a hidden one empty
            var names = Reads(value).Concat(Reads(label)).Distinct(StringComparer.Ordinal).ToList();
            string Read(string n) => hidden.Contains(n) ? "NULL" : Reads(value).Contains(n) ? RecordSql.Column(type, n) : RecordFields.Shown(type, n, request.Culture);
            var wide = OptionsSql(type, names.Select(Read).ToList(), filter.Sql, orderColumns, Reads(label).Where(n => !hidden.Contains(n)).Select(Read).ToList(), distinct, limit);
            return OptionInputs.WithFirst(first, (await RecordDb.RowsAsync(db, wide, parameters, names, ct)).Select(r => Option(value, label, r)).ToList());
        }
        var shown = RecordFields.Shown(type, label, request.Culture);   // SCRUM-1003: the Persian twin of the label for a Persian reader
        var sql = OptionsSql(type, [RecordSql.Column(type, value), shown], filter.Sql, orderColumns, [shown], distinct: false, limit);
        var rows = await RecordDb.RowsAsync(db, sql, parameters, ["value", "label"], ct);
        return OptionInputs.WithFirst(first, rows.Select(r => new FieldOption { Value = EntityJson.Show(r["value"]), Label = TranslatableText.Literal(EntityJson.Show(r["label"])) }).ToList());
    }
}
