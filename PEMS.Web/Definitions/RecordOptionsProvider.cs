using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>The options of a field from a model: <c>{ "kind": "provider", "provider": "record-options", "parameters": { "recordType":
/// "tool-loans-tool-category", "value": "id", "label": "title", "activeOnly": true, "where": { } } }</c>.</summary>
public sealed class RecordOptionsProvider(IServiceScopeFactory scopes) : DefinitionHandler("record-options"), IDataSourceProvider,
    IAccessGate<DataSourceRequest>
{
    public async Task<bool> MayAsync(DataSourceRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        return (await RecordChoicesOf.GateAsync(scope.ServiceProvider, request.Parameters, request.Roles, ct)).May;
    }

    public const int MaxOptions = 2000;
    /// <summary>One option for each different value of the field, none for an empty one: the words in use.</summary>
    public const string Distinct = "distinct";
    public bool Searches(IReadOnlyDictionary<string, string?> parameters) => OptionSearch.InDatabase(parameters);

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        RecordFields.CheckKey(parameters, errors);
        OptionInputs.CheckOrder(parameters, errors);   // order, the field that orders the options (for example sortOrder)
        foreach (var k in new[] { "value", "label" })
            if (parameters?[k] is { } n && !(RecordOptionLabels.IsLabel(Str(n)) && (k == "label" || RecordLookups.Names(Str(n)!).All(RecordSql.IsName))))
                errors.InvalidName("/" + k, $"parameters.{k} is a field name, or a template of field names such as \"{{name}} ({{state}})\".");
        RecordFilter.CheckWhere(parameters, errors);
        RecordAccess.CheckPermission(parameters?[RecordAccess.Permission], "/permission", errors);
        OptionInputs.CheckFirst(parameters, errors);
        OptionInputs.CheckExclude(parameters, errors);
        if (parameters?["exclude"] is not null && (parameters["where"] as JsonObject)?[RecordWhere.NotExists] is not null)
            errors.Overlap("/exclude", "A source has an exclude or a notExists in its where, not both.");
        RecordLookupPaths.CheckOptions(parameters, errors);   // options labelled by their path in a tree model
        RecordKeptOption.Check(parameters, errors);
        RecordChoicesOf.Check(parameters, errors);
        RecordOptionRows.Check(parameters, errors);   // more than the usual 2000 options
        if (On(parameters?[Distinct]) && (Str(parameters?["value"]) is not { } field || Str(parameters?["label"]) != field || EntityLabel.IsTemplate(field)))
            errors.WrongType("/" + Distinct, "distinct gives the values of one field: value and label name that field.");
    }

    /// <summary>The fields a value or a label reads: itself, or the placeholders of a template.</summary>
    public static IReadOnlyList<string> Reads(string valueOrLabel) => RecordLookups.Names(valueOrLabel);

    /// <summary>The where of the request with its <c>exclude</c> as the <c>notExists</c> it stands for.</summary>
    public static JsonObject? WhereOf(IReadOnlyDictionary<string, string?> parameters)
    {
        var where = parameters.Json("where") as JsonObject;
        if (parameters.Json("exclude") is not JsonObject excluded) return where;
        where ??= [];
        where[RecordWhere.NotExists] = excluded;
        return where;
    }

    /// <summary>The read of the options: the columns the value and the label read (<paramref name="columns"/>, each a field or NULL for one hidden from the
    /// reader), the rows of <paramref name="filterSql"/>, in the order field's order, then the label's, then the id's.</summary>
    public static string OptionsSql(RecordType type, IReadOnlyList<string> columns, string filterSql, IReadOnlyList<(string Column, bool Descending)> order,
        IReadOnlyList<string> labelColumns, int limit = MaxOptions)
    {
        // the database takes a column once in an order
        var ordered = order.Concat(labelColumns.Append(RecordSql.Column(type, "id")).Select(c => (Column: c, Descending: false)))
            .Where(o => o.Column != "NULL").DistinctBy(o => o.Column, StringComparer.Ordinal).Select(o => o.Column + (o.Descending ? " DESC" : ""));
        // a column read twice (the value is also the label) gets another name: an order by a name that stands twice is refused
        var read = columns.Select((c, i) => columns.Take(i).Contains(c, StringComparer.Ordinal) ? $"{c} AS [{i}]" : c);
        return $"SELECT TOP ({limit}) {string.Join(", ", read)} FROM {RecordSql.Quoted(type.Key)}{filterSql} ORDER BY "
            + $"{string.Join(", ", ordered)};";
    }

    /// <summary>The different values the rows of <paramref name="filter"/> hold in a field, in their order.</summary>
    public static string DistinctSql(RecordType type, string field, RecordFilter filter, int limit)
    {
        var column = RecordSql.Column(type, field);
        filter.Add(column + " <> N''");   // an empty value (NULL too) is no word
        return $"SELECT DISTINCT TOP ({limit}) {column} FROM {RecordSql.Quoted(type.Key)}{filter.Sql} ORDER BY {column};";
    }

    /// <summary>One option of a read row: a template label drops its empty parts (as a lookup label), a template value keeps every part where it stands (a
    /// composite key).</summary>
    public static FieldOption Option(string value, string label, IReadOnlyDictionary<string, object?> row)
        => new()
        {
            Value = EntityLabel.IsTemplate(value)
                ? RecordLookups.Names(value).Aggregate(value,
                    (text, name) => text.Replace("{" + name + "}", EntityJson.Show(row.GetValueOrDefault(name)), StringComparison.Ordinal))
                : EntityJson.Show(row.GetValueOrDefault(value)),
            Label = TranslatableText.Literal(EntityLabel.IsTemplate(label) ? RecordLookups.Compose(label, n => row.GetValueOrDefault(n)) ?? ""
                : EntityJson.Show(row.GetValueOrDefault(label))),
        };

    public async Task<IReadOnlyList<FieldOption>> LoadAsync(DataSourceRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var options = await ReadAsync(scope.ServiceProvider, request, ct);
        if (!request.Parameters.ContainsKey(RecordKeptOption.Key)) return options;
        return await RecordKeptOption.AddAsync(scope.ServiceProvider, scope.ServiceProvider.GetRequiredService<PEMSDbContext>(), request, options, OneAsync,
            ct);

        // the option of one value, whatever the conditions of the source
        Task<IReadOnlyList<FieldOption>> OneAsync(string value)
        {
            var one = request.Parameters.Where(p => p.Key is "recordType" or "value" or "label" or RecordAccess.Permission)
                .ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
            one["activeOnly"] = "false";
            one["where"] = new JsonObject { [request.Parameters.GetValueOrDefault("value") ?? "id"] = value }.ToJsonString();
            return ReadAsync(scope.ServiceProvider, request with { Parameters = one, Search = null }, ct);
        }
    }

    private static async Task<IReadOnlyList<FieldOption>> ReadAsync(IServiceProvider services, DataSourceRequest request, CancellationToken ct)
    {
        var (type, may) = await RecordChoicesOf.GateAsync(services, request.Parameters, request.Roles, ct);   // the gate MayAsync asks
        if (type is null) throw new InvalidOperationException("unknown record type");
        if (!may) return [];
        var value = request.Parameters.GetValueOrDefault("value") ?? "id";
        var label = request.Parameters.GetValueOrDefault("label") ?? type.TitleField ?? "id";
        var order = OptionInputs.Order(request.Parameters.GetValueOrDefault("order"));
        var limit = RecordOptionRows.Of(request.Parameters);
        if (RecordFields.Unknown(type, Reads(value).Concat(RecordOptionLabels.Own(label)).Concat(order.Select(o => o.Field))) is { } unknown)
            throw new InvalidOperationException($"'{unknown}' is not a field of {type.Key}.");
        // a value field the reader may not read gives no options; a hidden label or order falls back to the id
        var hidden = type.HiddenFrom(request.Roles);
        if (Reads(value).Any(hidden.Contains)) return [];
        if (hidden.Contains(label)) label = "id";
        var labels = await RecordOptionLabels.SqlAsync(services, type, label, hidden, request.Roles, request.Culture, ct);
        var orderColumns = order.Where(o => !hidden.Contains(o.Field)).Select(o => (RecordSql.Column(type, o.Field), o.Descending)).ToList();
        var first = request.Parameters.GetValueOrDefault("first");
        var parameters = new List<object?>();
        var filter = new RecordFilter(type, parameters);
        RecordRowAccess.Apply(filter, type, request.Roles, request.UserName);
        if (request.Parameters.GetValueOrDefault("activeOnly") is not "false") filter.Add(RecordSql.Column(type, "is-active") + " = 1");
        await filter.WhereAsync(services, WhereOf(request.Parameters), name => request.Query?.GetValueOrDefault(name), request.UserName, ct);
        var db = services.GetRequiredService<PEMSDbContext>();
        if (request.Parameters.GetValueOrDefault(Distinct) == "true")
        {
            if (request.Search is { } typed) limit = typed.Narrow(filter, type, value, [RecordSql.Column(type, value)]);
            var words = await RecordDb.RowsAsync(db, DistinctSql(type, value, filter, limit), parameters, ["value"], ct);
            return words.Select(r => Option("value", "value", r)).ToList();
        }
        // the options of a tree model labelled by their path among the options read, in the order of the path
        var path = request.Parameters.Json(RecordLookupPaths.Property);
        var treeParent = path is not null && RecordLookupPaths.IsPath(path) ? RecordLookupPaths.ParentOf(type) : null;
        if (request.Search is { } search)
        {
            limit = search.Narrow(filter, type, value, labels.Values.Where(sql => sql != RecordOptionLabels.Unseen).ToList());
            if (treeParent is not null)
                return await RecordLookupPaths.FoundAsync(services, db, type, path!, value, label, filter.Sql, parameters, request, limit, ct);
        }
        if (treeParent is not null)
            return OptionInputs.WithFirst(first,
                await RecordLookupPaths.OptionsAsync(db, type, treeParent, value, label, filter.Sql, parameters, path!, request.Culture, limit, ct));
        return OptionInputs.WithFirst(first, await ReadRowsAsync(db, type, value, label, labels, filter.Sql, parameters, orderColumns, limit, ct));
    }

    // the options of the read rows: a composed value or label from every field it reads, else the two columns
    private static async Task<IReadOnlyList<FieldOption>> ReadRowsAsync(PEMSDbContext db, RecordType type, string value, string label,
        IReadOnlyDictionary<string, string> labels, string filterSql, List<object?> parameters, IReadOnlyList<(string Column, bool Descending)> order,
        int limit, CancellationToken ct)
    {
        if (EntityLabel.IsTemplate(value) || EntityLabel.IsTemplate(label))
        {
            // every field the value and the label read, once; the label's fields as a Persian reader sees them, a hidden one empty
            var names = Reads(value).Concat(Reads(label)).Distinct(StringComparer.Ordinal).ToList();
            string Read(string n) => Reads(value).Contains(n) ? RecordSql.Column(type, n) : labels[n];
            var wide = OptionsSql(type, names.Select(Read).ToList(), filterSql, order, Reads(label).Select(Read).ToList(), limit);
            return (await RecordDb.RowsAsync(db, wide, parameters, names, ct)).Select(r => Option(value, label, r)).ToList();
        }
        var shown = labels[label];   // the Persian twin of the label for a Persian reader
        var sql = OptionsSql(type, [RecordSql.Column(type, value), shown], filterSql, order, [shown], limit);
        var rows = await RecordDb.RowsAsync(db, sql, parameters, ["value", "label"], ct);
        return rows.Select(r => new FieldOption { Value = EntityJson.Show(r["value"]),
            Label = TranslatableText.Literal(EntityJson.Show(r["label"])) }).ToList();
    }
}
