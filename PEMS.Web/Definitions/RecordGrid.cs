using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;

namespace PEMS.Web.Definitions;

/// <summary>
/// Grid rows of a record type: <c>{ "kind": "grid", "provider": "record", "parameters": { "recordType": "tool-loans-loan", "fields": ["code", "toolName", "dueDate", "isActive"], "search": ["code", "toolName"],
/// "sort": ["-dueDate"], "where": { "borrower": "$user" }, "lookups": [ { "name": "categoryName", "field": "categoryId", "label": "title" } ] } }</c>. <c>id</c> is always returned. A lookup adds the label of
/// the row a lookup field points to (read with the target's own rights).
/// SCRUM-1034: <c>"tree": { "parent": "parentId", "label": "title" }</c> reads a hierarchy (a lookup of the type to itself) in tree order: children after their parent, siblings in the
/// grid's sort, each row with <c>depth</c> and <c>treeLabel</c> (the label indented by its depth); a row whose parent is filtered out stands at the top level. At most <see cref="MaxTreeRows"/> rows.
/// </summary>
public sealed class RecordGridProvider(IServiceScopeFactory scopes) : IGridDataProvider, IAccessGate<GridDataRequest>, IRowsGate, IReadsUnderPermission
{
    public Task<bool> SeesRowsAsync(GridDataRequest request, CancellationToken ct) => RecordFieldGrants.SeesRowsAsync(scopes, request.Parameters, request.Roles, ct);

    public Task<bool> MayAsync(GridDataRequest request, CancellationToken ct) => RecordFieldGrants.MayReadAsync(scopes, request.Parameters, request.Roles, ct);   // SCRUM-1283, SCRUM-1398

    public string Key => "record";
    public IReadOnlyCollection<string>? AllowedRoles => null;
    public const int MaxTreeRows = 2000;

    /// <summary>
    /// SCRUM-1250 (MOC pilot): <c>"as": { "mocNumber": "moc-number", "mocId": "id", "discipline": "disciplineName" }</c> copies a read column (a field, id or a lookup name) to a second name
    /// in every row, and the grid's sort and filters may name the second name of a field. The value is the same; nothing else is read.
    /// </summary>
    public const string AliasParameter = "as";
    public const int MaxAliases = 50;
    private const int MaxTreeDepth = 12;

    /// <summary>SCRUM-1034: the rows in tree order with their depth: children after their parent, siblings in the order given; a row whose parent is not among the rows (filtered out or
    /// empty) is at the top level; rows caught in a loop of parents follow at the top level. Pure.</summary>
    public static IReadOnlyList<(Dictionary<string, object?> Row, int Depth)> Walk(IReadOnlyList<Dictionary<string, object?>> rows, string parent)
    {
        static string? KeyOf(object? v) => v is null or DBNull ? null : Convert.ToString(v, CultureInfo.InvariantCulture);
        var ids = rows.Select(r => KeyOf(r.GetValueOrDefault("id"))).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var children = rows.GroupBy(r => KeyOf(r.GetValueOrDefault(parent)) is { } p && ids.Contains(p) ? p : "", StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        var result = new List<(Dictionary<string, object?> Row, int Depth)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Add(string key, int depth)
        {
            if (depth > MaxTreeDepth || !children.TryGetValue(key, out var list)) return;
            foreach (var row in list)
            {
                if (!seen.Add(KeyOf(row.GetValueOrDefault("id")) ?? "")) continue;
                result.Add((row, depth));
                Add(KeyOf(row.GetValueOrDefault("id")) ?? "", depth + 1);
            }
        }
        Add("", 0);
        foreach (var row in rows)
        {
            var id = KeyOf(row.GetValueOrDefault("id")) ?? "";
            if (!seen.Add(id)) continue;
            result.Add((row, 0));
            Add(id, 1);
        }
        return result;
    }

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        RecordFields.CheckKey(parameters, errors);
        var fields = EntityJson.Names(parameters?["fields"]);
        if (fields.Count == 0) errors.Required("/fields", "A grid needs the list of fields it exposes.");
        RecordFields.CheckNames(fields, "/fields", errors);
        bool IsField(JsonNode? node, bool orId = false) => EntityJson.Str(node) is { } name && (fields.Contains(name) || orId && name == "id");
        bool Exposed(string name) => fields.Contains(name) || LabelSort(name) is { } via && fields.Contains(via.Lookup);   // SCRUM-1250 (G5): or lookup.property, a field of the record a lookup among the fields points to
        foreach (var s in EntityJson.Names(parameters?["search"]))
            if (!Exposed(s)) errors.NotExposed("/search", $"The searched '{s}' must be one of the fields, or lookup.property of a lookup field among them.");
        errors.Expect(parameters?["searchParam"], x => EntityJson.Str(x) is { } name && RecordLookups.Label.IsMatch(name), "/searchParam", "searchParam names the request parameter whose text searches the grid (letters and digits).");
        RecordRowsFrom.Check(parameters, fields, errors);   // SCRUM-1250 (G7)
        RecordSearchWords.Check(parameters, errors);   // SCRUM-1250 (ERP round 1)
        RecordLinkTexts.Check(parameters, fields, errors);   // SCRUM-1250 (ERP round 1): the names of the rows a link-list field links
        foreach (var s in EntityJson.Names(parameters?["sort"]))
            if (s.TrimStart('-') is var sorted && sorted != "id" && !Exposed(sorted) && !RecordShownColumns.Sorts(parameters, sorted))
                errors.NotExposed("/sort", $"The default sort '{s}' must be one of the fields, or lookup.field: a field of the record a lookup field of the grid points to.");
        RecordOrderBy.Check(parameters, errors);   // SCRUM-1069
        // SCRUM-1009: value and label name two of the fields, so the grid can feed a dependent select (items[].value / items[].label)
        foreach (var k in new[] { "value", "label" })
            if (parameters?[k] is { } node && !IsField(node, orId: true) && !Named(parameters["labels"]).Contains(EntityJson.Str(node)))   // SCRUM-1250 (ERP round 1): or a "labels" column, so a choice may read "name-code"
                errors.NotExposed("/" + k, $"{k} names one of the fields, or a labels column.");
        PhaseColumns.Validate(parameters?[PhaseColumns.Property], fields, errors);   // SCRUM-1350
        static bool IsColumnName(JsonNode node) => EntityJson.Str(node) is { } name && RecordLookups.ColumnName.IsMatch(name);   // SCRUM-1250 (wave 2c)
        errors.Expect(parameters?["inactiveParam"], IsColumnName, "/inactiveParam", "inactiveParam names the request parameter that adds the inactive rows when it is true (letters and digits).");
        errors.Expect(parameters?["versionAs"], IsColumnName, "/versionAs", "versionAs names the new column that carries the row version (letters and digits).");
        RecordRootsOnly.Validate(parameters?[RecordRootsOnly.Parameter], fields, errors);   // SCRUM-1082
        errors.Expect(parameters?["asStored"], IsYesNo, "/asStored", "asStored is true or false: the fields as they are stored, without the Persian twin.");
        RecordFilter.CheckWhere(parameters, errors);
        RecordAccess.CheckAllRows(parameters, errors);   // SCRUM-1250 (wave 2d)
        RecordAccess.CheckPermission(parameters?[RecordAccess.Permission], "/permission", errors);   // SCRUM-1364
        RecordGates.CheckParameter(parameters, errors);   // SCRUM-1111 (ERP finish B3): "gate" names a row gate of the model
        RecordOtherSide.Check(parameters, fields, errors);   // SCRUM-1250 (wave 2, P22): the other side of a two-sided link row
        RecordLookups.Check(parameters, RecordOtherSide.Name(parameters) is { } otherName ? [.. fields, otherName] : fields, "fields", errors);
        // SCRUM-1250 (wave 2, P5): the read-time columns (counts, labels, computed) and the cap; their names are new columns beside the fields, the lookup columns and the second names
        RecordReadColumns.Check(parameters, fields.Concat(RecordOtherSide.Added(parameters)).Concat((parameters?["lookups"] as JsonArray ?? []).OfType<JsonObject>()
            .SelectMany(l => new[] { EntityJson.Str(l["name"]), EntityJson.Str(l["visibleAs"]) }.Concat((l["columns"] as JsonObject)?.Select(c => (string?)c.Key) ?? [])).OfType<string>())
            .Concat((parameters?[AliasParameter] as JsonObject)?.Select(a => a.Key) ?? []).Concat(PhaseColumns.Names(parameters?[PhaseColumns.Property])), errors);   // SCRUM-1350: and the phase columns
        // SCRUM-1250 (MOC pilot): "as" gives a read column a second name, so a page keeps binding the names it bound before (a model's slugs are kebab case)
        if (parameters?[AliasParameter] is { } aliasNode)
        {
            var sources = Named(parameters["lookups"]).Concat(RecordReadColumns.Added(parameters)).ToList();
            if (aliasNode is not JsonObject aliases || aliases.Count is 0 or > MaxAliases || aliases.Any(a => !RecordLookups.Label.IsMatch(a.Key) || !IsField(a.Value, orId: true) && !sources.Contains(EntityJson.Str(a.Value))))
                errors.NotExposed("/" + AliasParameter, $"as maps 1 to {MaxAliases} column names (letters and digits) to a field, id, a lookup name or an added column of the source: the row carries the same value under both.");
        }
        errors.AddRange(GridOverlaps.Validate(parameters, fields, "id"));   // SCRUM-1398
        if (parameters?["tree"] is { } tree)   // SCRUM-1034
        {
            if (!IsField((tree as JsonObject)?["parent"])) errors.NotExposed("/tree/parent", "tree names its parent lookup (parent), one of the fields.");
            else if (tree["label"] is { } label && !IsField(label)) errors.NotExposed("/tree/label", "The label of a tree is one of the fields.");
        }
        if (parameters?["nodes"] is { } nodes)   // SCRUM-1302 (A13)
        {
            if (!IsField((nodes as JsonObject)?["parent"])) errors.NotExposed("/nodes/parent", "nodes names its parent lookup (parent), one of the fields.");
            else if (nodes["label"] is { } label && !IsField(label, orId: true)) errors.NotExposed("/nodes/label", "The label of the nodes is one of the fields or id.");
            if (parameters["tree"] is not null) errors.Add(new("/nodes", "overlap", "Def_Err_Overlap", "A source reads the whole tree in order (tree) or one level at a time (nodes), not both."));
        }
        return errors;
    }

    /// <summary>The <c>name</c> of each entry of a list of columns (<c>lookups</c>, <c>labels</c>).</summary>
    private static IEnumerable<string?> Named(JsonNode? list) => (list as JsonArray ?? []).OfType<JsonObject>().Select(o => EntityJson.Str(o["name"])).OfType<string>();

    /// <summary>SCRUM-1250 (wave 2): a default sort by a field of a looked-up record, <c>"category.name"</c> (or <c>"-category.name"</c>): the lookup field and the field of its target; null for a plain name.</summary>
    public static (string Lookup, string Field)? LabelSort(string sort)
        => sort.TrimStart('-').Split('.') is { Length: 2 } parts && parts[0].Length > 0 && parts[1].Length > 0 ? (parts[0], parts[1]) : null;

    /// <summary>The order of <see cref="LabelSort"/>: the value of <paramref name="field"/> of the row of <paramref name="target"/> the lookup points to, as a reader in <paramref name="culture"/> sees it
    /// (the Persian twin for a Persian reader). The target's columns are read inside their own select, so a column of the same name in both tables stays the row's.</summary>
    public static string LabelOrderSql(RecordType type, string lookup, RecordType target, string field, string? culture)
        => $"(SELECT TOP (1) t.[v] FROM (SELECT {RecordSql.Sys(target, "id")} AS [k], {RecordFields.Shown(target, field, culture)} AS [v] FROM {RecordSql.Quoted(target.Key)}) t WHERE t.[k] = {RecordSql.Column(type, lookup)})";

    /// <summary>SCRUM-1250 (wave 2): the order by a property of the entity row the lookup field points to; null when the field is no lookup to an entity or the property is unknown.</summary>
    public static string? EntityLabelOrderSql(RecordType type, string lookup, string property)
    {
        if (type.Field(lookup) is not { Type: "lookup", Target: { } target } || RecordEntityLookups.EntityName(target) is not { } entityName
            || RecordWhere.EntityKeyTable(entityName) is not { } entity || !entity.Columns.TryGetValue(property, out var column)) return null;
        var own = RecordSql.Column(type, lookup);
        return $"(SELECT TOP (1) e_s.{column} FROM {entity.Table} e_s WHERE e_s.{entity.Key} = {(own.StartsWith('[') ? RecordSql.Quoted(type.Key) + "." : "")}{own})";
    }

    /// <summary>
    /// SCRUM-1250 (G5): the SQL value of <paramref name="field"/> of the row a lookup field points to (a property of the entity row, or a text field of the target model that the reader may read), for a
    /// search over <c>lookup.property</c>; null when the lookup or the property does not fit. Shared by a grid's quick search and the global search of a record type.
    /// </summary>
    public static async Task<string?> SearchViaSqlAsync(IServiceProvider services, RecordType type, string lookup, string field, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        if (EntityLabelOrderSql(type, lookup, field) is { } viaEntity) return viaEntity;
        return type.Field(lookup) is { Type: "lookup", Target: { } viaKey } && RecordSql.IsModelKey(viaKey, out _, out _)
            && await services.GetRequiredService<RecordTypeRegistry>().GetAsync(viaKey, ct) is { } viaTarget && RecordFields.Of(viaTarget, field) is { IsText: true } && !viaTarget.HiddenFrom(roles).Contains(field)
            ? LabelOrderSql(type, lookup, viaTarget, field, null) : null;
    }

    /// <summary>SCRUM-1080: the order with the id last, once: SQL Server refuses a column that stands twice in an ORDER BY (error 169), so a sort that names the id keeps its own place and direction. Pure.</summary>
    public static List<string> WithId(IEnumerable<string> order, string idColumn)
    {
        var list = order.ToList();
        var first = list.FindIndex(o => o.StartsWith(idColumn + " ", StringComparison.OrdinalIgnoreCase));
        if (first < 0) list.Add(idColumn + " ASC");
        else for (var i = list.Count - 1; i > first; i--) if (list[i].StartsWith(idColumn + " ", StringComparison.OrdinalIgnoreCase)) list.RemoveAt(i);
        return list;
    }

    /// <summary>The field a sort names: the field its second name ("as") stands for, else the field of that very name (the second name stands for a looked-up label), else none.</summary>
    public static string? SortField(IReadOnlyList<string> fields, string source, string asked)
        => fields.FirstOrDefault(n => string.Equals(n, source, StringComparison.OrdinalIgnoreCase)) ?? fields.FirstOrDefault(n => string.Equals(n, asked, StringComparison.OrdinalIgnoreCase));

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var (type, may) = await RecordFieldGrants.GateAsync(scope.ServiceProvider, request.Parameters, request.Roles, ct);   // SCRUM-1283: the gate MayAsync asks
        if (type is null) throw new GridQueryException("unknown record type");
        if (!may) throw new UnauthorizedAccessException();
        return await new RecordGridRead(scope.ServiceProvider, type, request, ct).RunAsync();
    }
}
