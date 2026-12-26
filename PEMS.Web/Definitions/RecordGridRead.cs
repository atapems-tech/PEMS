using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Expressions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>
/// One read of a record grid (<see cref="RecordGridProvider"/>): the fixed conditions of the definition, what the user adds (filters, search, a tree level), the order, the page of rows and the columns
/// added to them. The reader's right to the type was asked before; every statement here carries the row access of the reader and takes values as parameters only.
/// </summary>
internal sealed class RecordGridRead
{
    private readonly IServiceProvider _services;
    private readonly RecordType _type;
    private readonly GridDataRequest _request;
    private readonly CancellationToken _ct;
    private readonly PEMSDbContext _db;
    private readonly List<string> _fields;
    private readonly IReadOnlyList<string> _searched;
    // SCRUM-1263: a field the reader may not read is read as empty and is never filtered, searched or sorted by, so no value of it leaks
    private readonly IReadOnlySet<string> _hidden;   
    private readonly List<string> _open;                // the fields without the hidden ones
    // the culture the fields are shown in; null ("asStored") reads and sorts them as they are stored, without the Persian twin
    private readonly string? _shownIn;               
    private readonly List<(string Name, string Source)> _aliases;
    private readonly JsonArray? _lookups, _counts;
    // SCRUM-1250 (P5): "limit" caps the rows under the fixed conditions; what the user adds then filters within them
    private readonly int? _cap;                      
    private readonly List<string> _defaultOrder;
    private readonly RecordComputedSql _computed;
    private readonly List<object?> _parameters = [];
    // the names whose url filter is a parameter of the definition, not a column filter
    private readonly HashSet<string> _consumed = new(StringComparer.OrdinalIgnoreCase);
    private RecordFilter _filter;
    private JsonObject? _where;

    public RecordGridRead(IServiceProvider services, RecordType type, GridDataRequest request, CancellationToken ct)
    {
        (_services, _type, _request, _ct) = (services, type, request, ct);
        _db = services.GetRequiredService<PEMSDbContext>();
        _fields = EntityJson.Names(Json("fields")).Append("id").Distinct(StringComparer.Ordinal).ToList();
        _searched = EntityJson.Names(Json("search"));
        _hidden = type.HiddenFrom(request.Roles);
        _open = _fields.Where(n => !_hidden.Contains(n)).ToList();
        _shownIn = Yes("asStored") ? null : request.Culture;
        _aliases = (Json(RecordGridProvider.AliasParameter) as JsonObject ?? []).Where(a => EntityJson.Str(a.Value) is not null).Select(a => (a.Key, EntityJson.Str(a.Value)!)).ToList();
        _lookups = Json("lookups") as JsonArray;
        _counts = Json("counts") as JsonArray;
        _cap = RecordReadColumns.Limit(Text("limit"));
        _defaultOrder = RecordOrderBy.Sql(type, Text(RecordOrderBy.Parameter), _hidden).ToList();
        _computed = new RecordComputedSql(request.Parameters, CultureInfo.CurrentUICulture.Name, GivenAsync, columns => RecordComputedSql.ContextAsync(services, _db, columns, request.Roles, request.UserName, ct));
        _filter = new RecordFilter(type, _parameters);
    }

    private string? Text(string parameter) => _request.Parameters.GetValueOrDefault(parameter);

    private JsonNode? Json(string parameter) => _request.Parameters.Json(parameter);

    private bool Yes(string parameter) => string.Equals(Text(parameter), "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>SCRUM-1086: a parameter of the request, also when the page sends it as a filter ("f.id=7"): the where of a count binds it as the where of the source does.</summary>
    private string? Asked(string name) => _request.Queried(name) ?? _request.Filtered(name);

    /// <summary>SCRUM-1250 (P8): a parameter of the where: the url equality filter of the same name ("f.id=7"), which it consumes, as in the entity grid; else from the query.</summary>
    private string? Consumed(string name)
    {
        _consumed.Add(name);
        return _request.Filtered(name) ?? _request.Queried(name);
    }

    /// <summary>SCRUM-1250: the name a sort or filter means: it may be the second name ("as") of a field.</summary>
    private string Source(string name) => _aliases.FirstOrDefault(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase)).Source ?? name;

    private bool IsField(string name) => _fields.Contains(Source(name), StringComparer.OrdinalIgnoreCase);

    private string Read(string field) => _hidden.Contains(field) ? "NULL" : RecordFields.Shown(_type, field, _shownIn);

    private static int? Id(Dictionary<string, object?> row) => RecordLookups.Id(row.GetValueOrDefault("id"));

    public async Task<(IReadOnlyList<object> Items, int Total)> RunAsync()
    {
        if (RecordFields.Unknown(_type, _fields.Concat(_searched.Where(n => !n.Contains('.')))) is { } unknown)
            throw new GridQueryException($"'{unknown}' is not a field of {_type.Key}.");
        await FixedAsync();
        var fixedSql = _filter.Sql;
        if (_cap is not null) _filter = new RecordFilter(_type, _parameters) { Targets = _filter.Targets, RowsIn = _filter.RowsIn };
        var filters = _request.Grid.Filters.Where(f => !(f.Op is "eq" or "" && _consumed.Contains(f.Field))).ToList();
        var worked = await WorkedAsync(filters);
        if (worked.Count > 0) return await WholeListAsync(worked);
        foreach (var f in filters)
            if (await LabelSqlAsync(f.Field) is { } label) _filter.Add(RecordLabelColumns.Condition(label, f, _filter.Param));
            else if (await ShownAsync(f.Field) is { } shown) _filter.Add(RecordShownColumns.Condition(shown, f, _filter.Param));
            else _filter.Column(f with { Field = Source(f.Field) }, _open);
        await SearchAsync();
        // SCRUM-1302 (A13): one level of a tree for the tree picker: the children of ?parentId= (none: the roots); a search of two characters or more is a flat list over the whole tree
        var nodes = Json("nodes") as JsonObject;
        var nodeParent = Field(nodes?["parent"]);
        if (nodeParent is not null && _request.Grid.Search is not { Length: >= 2 })
        {
            var parentId = _request.Queried("parentId");
            _filter.Column(string.IsNullOrWhiteSpace(parentId) ? new GridFilter(nodeParent, "empty", "") : new GridFilter(nodeParent, "eq", parentId.Trim()), _open);
        }

        var order = await OrderAsync();
        var from = _cap is { } cap ? RecordReadColumns.CappedFrom(_type, cap, fixedSql, CapOrder(), _filter.Sql) : $" FROM {RecordSql.Quoted(_type.Key)}{_filter.Sql}";
        var total = await RecordDb.CountAsync(_db, "SELECT COUNT(*)" + from + ";", _parameters, _ct);
        List<Dictionary<string, object?>> rows;
        var tree = Json("tree") as JsonObject;
        if (nodeParent is null && Field(tree?["parent"]) is { } parent) (rows, total) = await TreeAsync(parent, LabelOf(tree!), from, order, total);
        else rows = await RowsAsync("", from, order, $" OFFSET @p{_parameters.Count} ROWS FETCH NEXT @p{_parameters.Count + 1} ROWS ONLY", (_request.Grid.Page - 1) * _request.Grid.PageSize, _request.Grid.PageSize);

        await OverlapsAsync(rows, total);
        await FillAsync(rows);
        if (nodeParent is not null) await NodesAsync(rows, nodeParent, LabelOf(nodes!));
        if (Json("rowsFrom") is { } rowsFrom) rows = RecordRowsFrom.Apply(rows, rowsFrom as JsonObject);   // SCRUM-1250 (G7)
        foreach (var helper in EntityJson.HiddenNames(Json("fields")))   // SCRUM-1250 (G8): helper columns are read, not sent
            foreach (var row in rows) row.Remove(helper);
        return (rows.Cast<object>().ToList(), total);
    }

    private string? Field(JsonNode? name) => EntityJson.Str(name) is { } field && _fields.Contains(field) ? field : null;

    /// <summary>The label of a tree or of its nodes: the field it names, else the title field, else the id.</summary>
    private string LabelOf(JsonObject spec) => Field(spec["label"]) ?? (_type.TitleField is { } title && _fields.Contains(title) ? title : "id");

    // ---- the conditions

    /// <summary>The row access of the reader, then the conditions of the definition.</summary>
    private async Task FixedAsync()
    {
        // SCRUM-1005; SCRUM-1250 (wave 2d): allRows reads the rows the where keeps
        if (!RecordAccess.AllRows(_request.Parameters)) RecordRowAccess.Apply(_filter, _type, _request.Roles, _request.UserName);
        // SCRUM-1111 (ERP finish B3): only the rows the named gate of the model lets through
        if (Text("gate") is { } gate) _filter.Add(RecordGates.Sql(_type, gate, _request.UserName, _filter.Param));
        // SCRUM-1250 (wave 2c): "inactiveParam": the rows are the active ones, unless the request's parameter of that name (the url filter "f.name=true", or the query) says "true"
        if (Text("inactiveParam") is { Length: > 0 } inactive && !string.Equals(Consumed(inactive)?.Trim(), "true", StringComparison.OrdinalIgnoreCase)) _filter.Add(RecordSql.Sys(_type, "isActive") + " = 1");
        // SCRUM-1250 (wave 2c): the url filter "f.name=text" of the search parameter is the search text, no column filter
        if (Text("searchParam") is { Length: > 0 } search) _consumed.Add(search);
        _where = await RecordWhere.PrepareAsync(_services, _filter, _type, Json("where") as JsonObject, Consumed, _ct);
        _filter.Fixed(_where, _request.UserName);
        RecordRootsOnly.Apply(_filter, _type, Json(RecordRootsOnly.Parameter) as JsonObject, Consumed);
    }

    /// <summary>SCRUM-1250 (G5): the text may come from a named request parameter, and "lookup.property" searches a property of the row a lookup points to.</summary>
    private async Task SearchAsync()
    {
        var text = string.IsNullOrWhiteSpace(_request.Grid.Search) && Text("searchParam") is { Length: > 0 } named ? _request.Filtered(named) ?? _request.Queried(named) : _request.Grid.Search;
        var via = new List<string>();
        foreach (var dotted in _searched.Where(n => n.Contains('.')))
            if (RecordGridProvider.LabelSort(dotted) is { } label && _open.Contains(label.Lookup)
                && await RecordGridProvider.SearchViaSqlAsync(_services, _type, label.Lookup, label.Field, _request.Roles, _ct) is { } sql) via.Add(sql);
        _filter.Search(text, _searched.Where(s => !s.Contains('.') && !_hidden.Contains(s) && RecordFields.Of(_type, s)!.IsText).ToList(), via, RecordSearchWords.On(Text(RecordSearchWords.Key)));
    }

    // ---- columns that are no field, worked out by the database

    /// <summary>SCRUM-1086 (ERP finish B3): a name that is no field may be a lookup column: its filter and sort are by the label it shows, SCRUM-1350: or by a template of it ("{FirstName} {LastName}").</summary>
    private async Task<string?> LabelSqlAsync(string name) => _cap is not null || IsField(name) ? null
        : await RecordLabelColumns.SqlAsync(_services, _type, _lookups, name, _open, _request.Roles, _request.Culture, _ct)
          ?? await RecordLabelTemplates.SqlAsync(_services, _type, _lookups, name, _open, _request.Roles, _request.Culture, _ct);

    /// <summary>SCRUM-1086 (ERP finish B3): or a count or a path: its filter and sort are by the value it shows.</summary>
    private Task<RecordShownColumns.Column?> CountedAsync(string name)
        => RecordShownColumns.OfAsync(_services, _type, _counts, _lookups, name, _open, _request.Roles, _request.UserName, _request.Culture, Asked, _parameters, _ct);

    /// <summary>SCRUM-1384: the value a computed column or a composed label reads under a name.</summary>
    private async Task<(string Sql, SqlKind Kind)?> GivenAsync(string name)
    {
        if (!_fields.Contains(name))
            return await LabelSqlAsync(name) is { } text ? (text, SqlKind.Text) : await CountedAsync(name) is { } number ? RecordComputedSql.Field(number.Field, number.Sql) : null;
        if ((_lookups ?? []).Concat(_counts ?? []).Any(o => EntityJson.Str((o as JsonObject)?["name"]) == name)) return null;
        return _hidden.Contains(name) ? ("NULL", SqlKind.Nothing) : RecordComputedSql.Field(RecordFields.Of(_type, name)!, Read(name));
    }

    private async Task<RecordShownColumns.Column?> ShownAsync(string name) => _cap is not null || IsField(name) ? null : await CountedAsync(Source(name)) ?? await _computed.OfAsync(Source(name));

    // ---- columns worked out after the read (SCRUM-1086, ERP finish B3): the list is then narrowed and ordered in memory (RecordWholeList)

    /// <summary>The sorted and filtered names that only have a value after the read.</summary>
    private async Task<List<string>> WorkedAsync(IEnumerable<GridFilter> filters)
    {
        var added = RecordWholeList.Added(_request.Parameters);
        var worked = new List<string>();
        foreach (var asked in _request.Grid.Sort.Take(5).Select(s => s.Field).Concat(filters.Select(f => f.Field)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var source = Source(asked);
            if (IsField(asked) || !added.Contains(source, StringComparer.OrdinalIgnoreCase)) continue;
            if (_cap is not null || RecordShownColumns.Count(_counts, source) is null && RecordShownColumns.PathLookup(_lookups, source) is null && await LabelSqlAsync(asked) is null && await _computed.OfAsync(source) is null)
                worked.Add(Named(asked, added)!);
        }
        return worked;
    }

    /// <summary>A name as the rows have it: a second name, an added column or a field the reader may read.</summary>
    private string? Named(string asked, IEnumerable<string> added)
        => _aliases.Select(a => a.Name).Concat(added).Concat(_open).FirstOrDefault(n => string.Equals(n, asked, StringComparison.OrdinalIgnoreCase));

    private Task<(IReadOnlyList<object> Items, int Total)> WholeListAsync(List<string> worked)
    {
        var added = RecordWholeList.Added(_request.Parameters);
        var sorts = _request.Grid.Sort.Take(5).Select(s => s with { Field = Named(s.Field, added) ?? throw new GridQueryException($"'{s.Field}' cannot be sorted.") }).ToList();
        return RecordWholeList.ReadAsync(_request, worked, sorts, page => new RecordGridRead(_services, _type, page, _ct).RunAsync());
    }

    // ---- the order

    private static string Direction(bool descending) => descending ? " DESC" : " ASC";

    /// <summary>The order the request asks, else the one of the definition (SCRUM-1069: an expression comes first); the id last, so a page never repeats a row.</summary>
    private async Task<List<string>> OrderAsync()
    {
        var asked = _request.Grid.Sort.Count > 0;
        var sorts = asked ? _request.Grid.Sort : EntityJson.Names(Json("sort")).Select(s => new GridSort(s.TrimStart('-'), s.StartsWith('-'))).ToList();
        var order = asked ? [] : _defaultOrder.ToList();
        foreach (var s in sorts.Take(5))
        {
            // SCRUM-1250 (wave 2): only a default sort names a field of a looked-up record
            var sql = !asked && RecordGridProvider.LabelSort(s.Field) is { } label ? await TargetOrderAsync(s.Field, label.Lookup, label.Field) : await SortedAsync(s.Field, asked);
            if (sql is not null) order.Add(sql + Direction(s.Descending));
        }
        return RecordGridProvider.WithId(order, RecordSql.Sys(_type, "id"));
    }

    /// <summary>The order by a field of the row a lookup points to: a property of an entity row ("employee.FirstName") or a field of a model; null when the reader may not read that field.</summary>
    private async Task<string?> TargetOrderAsync(string asked, string lookup, string field)
    {
        if (_open.Contains(lookup))
        {
            if (RecordGridProvider.EntityLabelOrderSql(_type, lookup, field) is { } entityOrder) return entityOrder;
            if (_type.Field(lookup) is { Type: "lookup", Target: { } key } && RecordSql.IsModelKey(key, out _, out _)
                && await _services.GetRequiredService<RecordTypeRegistry>().GetAsync(key, _ct) is { } target && RecordFields.Of(target, field) is not null)
                return target.HiddenFrom(_request.Roles).Contains(field) ? null : RecordGridProvider.LabelOrderSql(_type, lookup, target, field, _request.Culture);
        }
        throw new GridQueryException($"'{asked}' cannot be sorted.");
    }

    /// <summary>The value a sort orders by; null when the order would show a value this reader may not see.</summary>
    private async Task<string?> SortedAsync(string name, bool asked)
    {
        if ((await LabelSqlAsync(name) ?? (await ShownAsync(name))?.Sql) is { } value) return value;
        // a default sort by a label the reader may not see
        if (!asked && !_fields.Contains(Source(name)) && RecordShownColumns.Is(_counts, _lookups, name)) return null;
        // SCRUM-1250 (wave 2): a second name that stands for a looked-up label ("category": the category's name) is no field; the field of that name is then the order
        var field = RecordGridProvider.SortField(_fields, Source(name), name) ?? throw new GridQueryException($"'{name}' cannot be sorted.");
        return _hidden.Contains(field) ? null : Read(field);
    }

    /// <summary>The order that says which rows a cap keeps: the default one by the fields.</summary>
    private string CapOrder()
        => string.Join(", ", RecordGridProvider.WithId(_defaultOrder.Concat(EntityJson.Names(Json("sort")).Where(s => _open.Contains(s.TrimStart('-'))).Select(s => Read(s.TrimStart('-')) + Direction(s.StartsWith('-')))), RecordSql.Sys(_type, "id")));

    // ---- the rows

    /// <summary>The fields of the rows; <paramref name="more"/> are the parameters after the ones of the conditions.</summary>
    private async Task<List<Dictionary<string, object?>>> RowsAsync(string top, string from, List<string> order, string paging, params object?[] more)
    {
        var sql = $"SELECT {top}{string.Join(", ", _fields.Select(Read))}{from} ORDER BY {string.Join(", ", order)}{paging};";
        var rows = await RecordDb.RowsAsync(_db, sql, [.. _parameters, .. more], _fields, _ct);
        foreach (var row in rows)
            foreach (var name in row.Keys.ToList()) row[name] = RecordValues.Shown(row[name]);
        return rows;
    }

    /// <summary>SCRUM-1034: the whole hierarchy in tree order (at most <see cref="RecordGridProvider.MaxTreeRows"/>), then the page of it.</summary>
    private async Task<(List<Dictionary<string, object?>> Rows, int Total)> TreeAsync(string parent, string label, string from, List<string> order, int total)
    {
        var walked = RecordGridProvider.Walk(await RowsAsync($"TOP (@p{_parameters.Count}) ", from, order, "", RecordGridProvider.MaxTreeRows), parent);
        foreach (var (row, depth) in walked)
        {
            row["depth"] = depth;
            row["treeLabel"] = new string('\u00A0', depth * 4) + Convert.ToString(row.GetValueOrDefault(label), CultureInfo.InvariantCulture);
        }
        return (walked.Select(w => w.Row).Skip((_request.Grid.Page - 1) * _request.Grid.PageSize).Take(_request.Grid.PageSize).ToList(), Math.Min(total, walked.Count));
    }

    /// <summary>SCRUM-1398: the overlap columns, before the computed ones (they may read them). The rows outside the page are read by the same source without its overlaps.</summary>
    private async Task OverlapsAsync(List<Dictionary<string, object?>> rows, int total)
    {
        if (Text(GridOverlaps.Key) is not { } overlaps) return;
        var plain = _request.Parameters.Where(p => p.Key != GridOverlaps.Key).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        var others = await GridOverlaps.OthersAsync(overlaps, rows, total, _request.Grid, "id", async asked =>
            (await new RecordGridRead(_services, _type, _request with { Grid = asked, Parameters = plain }, _ct).RunAsync()).Items.Cast<Dictionary<string, object?>>().ToList());
        GridOverlaps.Mark(overlaps, rows, others);
    }

    /// <summary>The columns the definition adds to the rows of the page. A hidden field was read empty, so nothing of it reaches a label, a template or an expression.</summary>
    private async Task FillAsync(List<Dictionary<string, object?>> rows)
    {
        // SCRUM-1250 (wave 2, P22): the other side and the direction of a two-sided link row, before the lookups (one lookup labels the other side)
        var lookupType = RecordOtherSide.Apply(_type, rows, Text(RecordOtherSide.Parameter), Asked);
        await RecordLookups.ApplyAsync(_services, _db, lookupType, rows, Text("lookups"), _request.Roles, _request.UserName, _request.Culture, _ct);
        // SCRUM-1250 (wave 2c): "versionAs": a column with the row version (hex) of each row, for a page that posts it back to an update or a move with a stale check
        if (Text("versionAs") is { Length: > 0 } versionName)
        {
            var versions = await ModelViews.VersionsAsync(_db, _type, rows.Select(Id).OfType<int>().ToList(), _ct);
            foreach (var row in rows) row[versionName] = Id(row) is { } id ? versions.GetValueOrDefault(id) : null;
        }
        // SCRUM-1250: a second name takes the value its source had as read, whatever the order of the names (it may be the name of another field); one of an added column waits for that column
        var added = new[] { "counts", RecordSourceCounts.Property, RecordNearest.Property, "labels", "computed" }.SelectMany(k => (Json(k) as JsonArray ?? []).OfType<JsonObject>())
            .Select(o => EntityJson.Str(o["name"])).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var ofFields = _aliases.Where(a => !added.Contains(a.Source)).ToList();
        foreach (var row in rows)
            foreach (var (name, value) in ofFields.Select(a => (a.Name, row.GetValueOrDefault(a.Source))).ToList()) row[name] = value;
        // SCRUM-1350: the phase access of the record a row belongs to, before the computed columns (they may read it)
        if (Json(PhaseColumns.Property) is JsonObject phase) await PhaseColumns.FillAsync(_services, phase, EntityJson.Str(phase["record"]) ?? "id", rows, _request.Roles, _request.Culture);
        await RecordReadColumns.ApplyAsync(_services, _db, rows, _request.Parameters, _request.Roles, _request.UserName, Asked, _ct);
        await RecordLinkTexts.ApplyAsync(_services, rows, _request.Parameters, _request.Roles, _ct);   // SCRUM-1250 (ERP round 1)
        foreach (var (name, source) in _aliases.Where(a => added.Contains(a.Source)))
            foreach (var row in rows) row[name] = row.GetValueOrDefault(source);
        // SCRUM-1009: the option shape of a dependent select (GET /d/{key}?f.{arg}=value answers items[].value and items[].label)
        if (Text("value") is null && Text("label") is null) return;
        foreach (var row in rows)
        {
            row["value"] = row.GetValueOrDefault(Text("value") ?? "id");
            row["label"] = row.GetValueOrDefault(Text("label") ?? _type.TitleField ?? "id");
        }
    }

    /// <summary>
    /// SCRUM-1302 (A13): the node shape of the tree picker (pems-tree-select) on each row: <c>value</c> the id, <c>text</c> the label, <c>hasChildren</c> whether a row the reader may see (row access
    /// and the fixed <c>where</c>) has it as its parent. One read for the page.
    /// </summary>
    private async Task NodesAsync(List<Dictionary<string, object?>> rows, string parent, string label)
    {
        var ids = rows.Select(Id).OfType<int>().Cast<object?>().ToList();
        var withChildren = new HashSet<int?>();
        if (ids.Count > 0)
        {
            // over the parameters of the page: an inRows of the where was looked up with them
            var filter = new RecordFilter(_type, _parameters) { Targets = _filter.Targets, RowsIn = _filter.RowsIn };
            RecordRowAccess.Apply(filter, _type, _request.Roles, _request.UserName);
            filter.Fixed(_where, _request.UserName);   // SCRUM-1250 (P8): the where the page was read with (its parameters bound)
            var column = RecordSql.Column(_type, parent);
            filter.Among(column, ids);
            var parents = await RecordDb.RowsAsync(_db, $"SELECT DISTINCT {column} FROM {RecordSql.Quoted(_type.Key)}{filter.Sql};", _parameters, ["parent"], _ct);
            withChildren = parents.Select(p => RecordLookups.Id(p["parent"])).ToHashSet();
        }
        foreach (var row in rows)
        {
            row["value"] = Convert.ToString(row.GetValueOrDefault("id"), CultureInfo.InvariantCulture);
            row["text"] = Convert.ToString(row.GetValueOrDefault(label), CultureInfo.InvariantCulture) ?? "";
            row["hasChildren"] = Id(row) is { } id && withChildren.Contains(id);
        }
    }
}
