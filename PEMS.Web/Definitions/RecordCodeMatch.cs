using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (ERP round 1): record-code-match, the rows of one or more models that carry a typed code (a part number, a drawing number, a tag), compared without its separators and case,
// so a form can show what already exists under that code before a second row is made, and a search can find a row by any of its codes.
//   { "kind": "grid", "provider": "record-code-match", "parameters": {
//       "probes": { "code": "q" },                       a name for each typed code and the request parameter that carries it
//       "mode": "has",                                   "is" (default): a stored code is the typed one; "has": a stored code holds the typed one, or a text of the row holds the typed text
//       "min": 2, "max": 20, "ignore": ["NA", "TBD"],    the least length of a compared code (default 2), the most rows (1 to 200, default 20), compared forms that are never a code
//       "anyOf": ["Example.View", "Example.Create"],     the source answers only for a user who holds one of these permissions
//       "except": "excludeId",                           the request parameter of a row id that the sources marked "except": true leave out (the row being edited)
//       "holder": { "text": "makerName", "id": "makerId", "recordType": "example.maker", "field": "name" },   whose code it is: a typed name, or the row of a model a typed id names
//       "sources": [ { "name": "Catalogue", "recordType": "example.part", "where": { "state": "done" }, "allRows": true, "except": true,
//                      "code": "part-number",                                              the row's own code: a later source does not repeat a row of the same code
//                      "codes": { "PartNumber": "part-number", "MakerPartNumber": "maker-part-number" },   the compared code fields, by the name a hit is reported under
//                      "compare": { "code": ["PartNumber", "MakerPartNumber"] },          which codes a probe is compared with (default: every code; an empty list: none)
//                      "texts": { "Description": "description" },                         mode "has": text fields searched for the typed text
//                      "lookups": [ { "name": "makerName", "field": "maker", "label": "name" } ],   label columns, as in a record grid
//                      "holder": ["makerName", "new-maker-name"],                         the row's holder: the first of these (fields or lookup names) that has a value
//                      "columns": { "description": "description", "maker": ["makerName", "new-maker-name"] },   more columns of the answer
//                      "order": "completed-at", "descending": true } ] } }
//   A code is compared by its letters and digits in upper case (SimilarNames.Key): "6ES7 214-1AG40" is "6ES72141AG40". The rows are narrowed in the database (the stored code without
//   space - / . _ in upper case) and compared again after the read. "allRows" reads past the model's row access (its read right stays): the rows are always bound by the typed code.
//                      a column is a field or lookup name, a list (the first that has a value) or { "join": ["part-number", "description"], "separator": " - " }
//   Rows: source, id, code, matchedOn (the name of the code or text that hit), match ("Exact" | "Partial"), holder ("Same" | "Other" | "Unknown", with a top "holder") and the columns.
//   Order: mode "has": exact rows, then by code; mode "is" with a holder: same, unknown, other, then by code; else the sources in their order.

/// <summary>The comparison of <c>record-code-match</c>. Pure.</summary>
public static class CodeMatches
{
    public const string Exact = "Exact", Partial = "Partial";
    private static readonly string[] Dropped = [" ", "-", "/", ".", "_"];

    /// <summary>The SQL form of a stored code that the typed form is compared with in the database: without the usual separators, in upper case.</summary>
    public static string Stored(string column) => "UPPER(" + Dropped.Aggregate(column, (sql, c) => $"REPLACE({sql}, N'{c}', N'')") + ")";

    /// <summary>Whether a compared form may be matched: long enough and not one of the ignored forms (place holders such as "NA").</summary>
    public static bool Usable(string key, int min, IReadOnlyCollection<string> ignore) => key.Length >= min && !ignore.Contains(key);

    /// <summary>
    /// The code (or text) of a row that hit and how. <paramref name="probes"/>: the typed codes by probe name, in their compared form; <paramref name="compare"/>: the code names a probe is
    /// compared with (a probe without an entry: every code); <paramref name="typedText"/>: the typed text in upper case (mode has). Null: the row is not a match.
    /// </summary>
    public static (string On, string Match)? Classify(bool has, IReadOnlyList<(string Name, string? Value)> codes, IReadOnlyDictionary<string, string> probes,
        IReadOnlyDictionary<string, IReadOnlyCollection<string>>? compare, IReadOnlyList<(string Name, string? Value)> texts, string? typedText)
    {
        bool Compared(string probe, string code) => compare is null || !compare.TryGetValue(probe, out var names) || names.Contains(code);
        foreach (var (name, value) in codes)
        {
            var key = SimilarNames.Key(value);
            if (key.Length > 0 && probes.Any(p => Compared(p.Key, name) && p.Value == key)) return (name, Exact);
        }
        if (!has) return null;
        foreach (var (name, value) in codes)
        {
            var key = SimilarNames.Key(value);
            if (key.Length > 0 && probes.Any(p => Compared(p.Key, name) && key.Contains(p.Value, StringComparison.Ordinal))) return (name, Partial);
        }
        if (texts.Count == 0 || string.IsNullOrEmpty(typedText)) return null;
        foreach (var (name, value) in texts) if (value is not null && value.ToUpperInvariant().Contains(typedText, StringComparison.Ordinal)) return (name, Partial);
        return (texts[0].Name, Partial);   // the database found the row by a code with another separator: reported under the first text
    }

    /// <summary>Whose code a row is, against the typed holder: Same, Other, or Unknown when either is not known.</summary>
    public static string Holder(string? typed, string? row)
    {
        var (a, b) = (SimilarNames.Key(typed), SimilarNames.Key(row));
        return a.Length == 0 || b.Length == 0 ? "Unknown" : a == b ? "Same" : "Other";
    }

    /// <summary>The rows in the order of the answer (see the head of the file), at most <paramref name="max"/>.</summary>
    public static List<Dictionary<string, object?>> Ordered(IEnumerable<Dictionary<string, object?>> rows, bool has, bool holder, int max)
    {
        static string Text(Dictionary<string, object?> r, string name) => r.GetValueOrDefault(name) as string ?? "";
        var ordered = has ? rows.OrderBy(r => Text(r, "match") == Exact ? 0 : 1).ThenBy(r => Text(r, "code"), StringComparer.OrdinalIgnoreCase)
            : holder ? rows.OrderBy(r => Text(r, "holder") switch { "Same" => 0, "Unknown" => 1, _ => 2 }).ThenBy(r => Text(r, "code"), StringComparer.OrdinalIgnoreCase)
            : rows.OrderBy(_ => 0);
        return ordered.Take(max).ToList();
    }
}

/// <summary>The rows of one or more models that carry a typed code (see the head of the file).</summary>
public sealed class RecordCodeMatchProvider(IServiceScopeFactory scopes) : IGridDataProvider, IAccessGate<GridDataRequest>
{
    public string Key => "record-code-match";
    public IReadOnlyCollection<string>? AllowedRoles => null;
    private static readonly CatalogInputs Properties = CatalogInputs.Of("source:record-code-match");
    private static readonly CatalogInputs SourceProperties = CatalogInputs.Of("source:record-code-match.source");
    private static readonly CatalogInputs HolderProperties = CatalogInputs.Of("source:record-code-match.holder");
    private static readonly string[] Reserved = [ "source", "id", "code", "matchedOn", "match", "holder" ];

    private static bool IsParameter(JsonNode? node) => EntityJson.Str(node) is { } name && RecordLookups.ColumnName.IsMatch(name);
    private static bool IsType(JsonNode? node) => EntityJson.Str(node) is { } key && (RecordSql.TypeKey.IsMatch(key) || RecordSql.IsModelKey(key, out _, out _));
    private static bool IsBool(JsonNode? node) => node is JsonValue v && v.TryGetValue<bool>(out _);

    /// <summary>The names a column (or the holder) of a source reads: one name or a list of them.</summary>
    /// <summary>SCRUM-1067: the names of a column: a name, a list (the first that has a value) or { join: names, separator } (all that have a value).</summary>
    private static List<string>? ColumnNames(JsonNode? node) => node is not JsonObject join ? Names(node)
        : join["join"] is JsonArray && join.All(p => p.Key is "join" or "separator") && (join["separator"] is null || EntityJson.Str(join["separator"]) is { Length: > 0 and <= 10 }) ? Names(join["join"]) : null;

    private static List<string>? Names(JsonNode? node) => node switch
    {
        JsonArray list when list.Count is >= 1 and <= 5 && list.All(n => RecordLookups.IsName(EntityJson.Str(n))) => list.Select(n => EntityJson.Str(n)!).ToList(),
        JsonValue when RecordLookups.IsName(EntityJson.Str(node)) => [EntityJson.Str(node)!],
        _ => null,
    };

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        void Wrong(string at, string message) => errors.Add(new(at, "wrong-type", "Def_Err_Type", message));
        if (parameters is null) { errors.Add(new("/sources", "required", "Def_Err_Required", "record-code-match needs probes and sources.")); return errors; }
        foreach (var p in parameters) if (!Properties.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a parameter of record-code-match."));
        var probes = parameters["probes"] as JsonObject;
        if (probes is null || probes.Count is 0 or > 5 || probes.Any(p => !RecordLookups.ColumnName.IsMatch(p.Key) || !IsParameter(p.Value)))
            Wrong("/probes", "probes is { name: the request parameter that carries a typed code }, 1 to 5.");
        if (parameters["mode"] is { } mode && EntityJson.Str(mode) is not ("is" or "has")) Wrong("/mode", "mode is \"is\" or \"has\".");
        if (parameters["min"] is { } min && !(min is JsonValue nv && nv.TryGetValue<int>(out var least) && least is >= 1 and <= 20)) errors.Add(new("/min", "range", "Def_Err_Range", "min is a whole number from 1 to 20."));
        if (parameters["max"] is { } max && !(max is JsonValue mv && mv.TryGetValue<int>(out var most) && most is >= 1 and <= 200)) errors.Add(new("/max", "range", "Def_Err_Range", "max is a whole number from 1 to 200."));
        if (parameters["ignore"] is { } ignore && !(ignore is JsonArray ignored && ignored.Count <= 50 && ignored.All(i => EntityJson.Str(i) is { Length: > 0 } form && form == SimilarNames.Key(form))))
            Wrong("/ignore", "ignore lists compared forms (letters and digits in upper case), at most 50.");
        if (parameters["anyOf"] is { } anyOf && !(anyOf is JsonArray held && held.Count is >= 1 and <= 10 && held.All(h => EntityJson.Str(h) is { } permission && RecordSql.Permission.IsMatch(permission))))
            Wrong("/anyOf", "anyOf lists 1 to 10 permission names (Module.Action).");
        if (parameters["except"] is { } except && !IsParameter(except)) Wrong("/except", "except names the request parameter that carries the id of a row to leave out.");
        if (parameters["holder"] is { } holderNode)
        {
            if (holderNode is not JsonObject holder || holder.Any(h => !HolderProperties.Contains(h.Key)) || (holder["text"] is null && holder["id"] is null)
                || (holder["text"] is { } text && !IsParameter(text)) || (holder["id"] is { } id && !IsParameter(id))
                || (holder["id"] is not null) != (holder["recordType"] is not null) || (holder["id"] is not null) != (holder["field"] is not null)
                || (holder["recordType"] is { } holderType && !IsType(holderType)) || (holder["field"] is { } holderField && !RecordSql.IsName(EntityJson.Str(holderField))))
                Wrong("/holder", "holder is { text: a request parameter with the typed name, and / or id: a request parameter with a row id, recordType and field: the model and its name field }.");
        }
        if (parameters["sources"] is not JsonArray sources || sources.Count is 0 or > 5) { Wrong("/sources", "sources lists 1 to 5 sources."); return errors; }
        for (var i = 0; i < sources.Count; i++)
        {
            var at = $"/sources/{i}";
            if (sources[i] is not JsonObject s) { Wrong(at, "A source is an object."); continue; }
            foreach (var p in s) if (!SourceProperties.Contains(p.Key)) errors.Add(new($"{at}/{p.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of a source of record-code-match."));
            if (!RecordLookups.ColumnName.IsMatch(EntityJson.Str(s["name"]) ?? "")) Wrong(at + "/name", "name is the word the rows of the source carry in the column source.");
            if (!IsType(s["recordType"])) errors.Add(new(at + "/recordType", "required", "Def_Err_Required", "recordType names the model of the source."));
            if (s["where"] is { } where && !RecordFilter.IsWhere(where)) Wrong(at + "/where", RecordFilter.WhereShape);
            foreach (var flag in new[] { "allRows", "except", "descending" }) if (s[flag] is { } node && !IsBool(node)) Wrong($"{at}/{flag}", flag + " is true or false.");
            if (s["except"] is not null && parameters["except"] is null) Wrong(at + "/except", "A source leaves a row out only when the parameters name except.");
            if (!RecordSql.IsName(EntityJson.Str(s["code"]))) errors.Add(new(at + "/code", "required", "Def_Err_Required", "code names the field that holds the row's own code."));
            var codes = s["codes"] as JsonObject;
            if (codes is null || codes.Count is 0 or > 8 || codes.Any(c => !RecordLookups.ColumnName.IsMatch(c.Key) || !RecordSql.IsName(EntityJson.Str(c.Value))))
                Wrong(at + "/codes", "codes is { name of the hit: a code field }, 1 to 8.");
            if (s["compare"] is { } compare && !(compare is JsonObject byProbe && byProbe.All(c => probes?.ContainsKey(c.Key) == true && c.Value is JsonArray names
                    && names.All(n => codes?.ContainsKey(EntityJson.Str(n) ?? "") == true))))
                Wrong(at + "/compare", "compare is { probe: [names of codes] }: the codes a probe is compared with (an empty list: none of this source).");
            if (s["texts"] is { } texts && !(texts is JsonObject searched && searched.Count is >= 1 and <= 5 && searched.All(t => RecordLookups.ColumnName.IsMatch(t.Key) && RecordSql.IsName(EntityJson.Str(t.Value)))))
                Wrong(at + "/texts", "texts is { name of the hit: a text field }, 1 to 5.");
            var read = new List<string?> { EntityJson.Str(s["code"]) };
            read.AddRange((s["lookups"] as JsonArray ?? []).OfType<JsonObject>().Select(l => EntityJson.Str(l["field"])));
            RecordLookups.Check(s, read.OfType<string>().ToList(), "fields of the lookups", errors);
            if (s["holder"] is { } rowHolder && Names(rowHolder) is null) Wrong(at + "/holder", "holder is a field or lookup name, or a list of up to 5: the first that has a value.");
            if (s["columns"] is { } columns && !(columns is JsonObject map && map.Count <= 20 && map.All(c => RecordLookups.ColumnName.IsMatch(c.Key) && !Reserved.Contains(c.Key) && ColumnNames(c.Value) is not null)))
                Wrong(at + "/columns", "columns is { column name: a field or lookup name, a list of up to 5 (the first that has a value), or { join: [up to 5 names], separator } }; source, id, code, matchedOn, match and holder are taken.");
            if (s["order"] is { } order && !RecordSql.IsName(EntityJson.Str(order))) Wrong(at + "/order", "order names the field the rows of the source are read by.");
        }
        return errors;
    }

    private static JsonNode? Json(GridDataRequest request, string name) => request.Parameters.GetValueOrDefault(name) is { Length: > 0 } text ? JsonNode.Parse(text) : null;

    private static async Task<bool> HoldsAsync(IServiceProvider services, GridDataRequest request, CancellationToken ct)
    {
        if (Json(request, "anyOf") is not JsonArray anyOf) return true;
        var access = services.GetRequiredService<IDefinitionAccess>();
        foreach (var permission in anyOf.Select(EntityJson.Str).OfType<string>()) if (await access.CanOpenAsync(permission, request.Roles, ct)) return true;
        return false;
    }

    public async Task<bool> MayAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        return await HoldsAsync(scope.ServiceProvider, request, ct);
    }

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        if (!await HoldsAsync(services, request, ct)) throw new UnauthorizedAccessException();
        var db = services.GetRequiredService<PEMSDbContext>();
        string? Asked(string name) => request.Grid.Filters.FirstOrDefault(f => f.Op is "eq" or "" && string.Equals(f.Field, name, StringComparison.OrdinalIgnoreCase))?.Value ?? request.Query?.GetValueOrDefault(name);
        int Number(string name, int fallback) => int.TryParse(request.Parameters.GetValueOrDefault(name), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : fallback;

        var has = request.Parameters.GetValueOrDefault("mode") == "has";
        var (min, max) = (Number("min", 2), Number("max", 20));
        var ignore = (Json(request, "ignore") as JsonArray ?? []).Select(EntityJson.Str).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var typed = (Json(request, "probes") as JsonObject ?? []).ToDictionary(p => p.Key, p => (Asked(EntityJson.Str(p.Value) ?? "") ?? "").Trim(), StringComparer.Ordinal);
        var probes = typed.Select(p => (p.Key, Form: SimilarNames.Key(p.Value))).Where(p => CodeMatches.Usable(p.Form, min, ignore)).ToDictionary(p => p.Key, p => p.Form, StringComparer.Ordinal);
        // mode has: the one typed text is also searched in the texts of a row, when it is long enough
        var typedText = has ? typed.Values.FirstOrDefault(v => v.Length >= min)?.ToUpperInvariant() : null;
        if (probes.Count == 0 && typedText is null) return ([], 0);

        var holder = Json(request, "holder") as JsonObject;
        var typedHolder = holder is null ? null : await HolderAsync(services, db, request, holder, Asked, ct);
        var exceptId = request.Parameters.GetValueOrDefault("except") is { Length: > 0 } exceptParameter
            && int.TryParse(Asked(exceptParameter), NumberStyles.None, CultureInfo.InvariantCulture, out var left) ? left : (int?)null;

        var look = new Look(has, max, probes, typedText, holder is not null, typedHolder, exceptId);
        var rows = new List<Dictionary<string, object?>>();
        var seen = new HashSet<string>(StringComparer.Ordinal);   // the own codes of the rows read so far: a later source does not repeat the same thing
        foreach (var s in (Json(request, "sources") as JsonArray ?? []).OfType<JsonObject>()) await SourceAsync(services, db, request, s, look, Asked, rows, seen, ct);
        var ordered = CodeMatches.Ordered(rows, has, holder is not null, max);
        return (ordered.Cast<object>().ToList(), ordered.Count);
    }

    /// <summary>What is looked for: the normalized forms of the typed codes, the typed text (mode has), the typed holder and the record left out.</summary>
    private sealed record Look(bool Has, int Max, IReadOnlyDictionary<string, string> Forms, string? Text, bool Holds, string? Holder, int? Except);

    /// <summary>The holder the reader typed: a text, or the name of the record that was picked, when the reader may read it.</summary>
    private static async Task<string?> HolderAsync(IServiceProvider services, PEMSDbContext db, GridDataRequest request, JsonObject holder, Func<string, string?> asked, CancellationToken ct)
    {
        var typedHolder = EntityJson.Str(holder["text"]) is { } textParameter ? asked(textParameter) : null;
        if (EntityJson.Str(holder["id"]) is { } idParameter && int.TryParse(asked(idParameter), NumberStyles.None, CultureInfo.InvariantCulture, out var holderId)
            && await services.GetRequiredService<RecordTypeRegistry>().GetAsync(EntityJson.Str(holder["recordType"]), ct) is { } holderType
            && EntityJson.Str(holder["field"]) is { } nameField && RecordFields.Of(holderType, nameField) is not null && await RecordAccess.CanReadAsync(services, holderType, request.Roles, ct))
        {
            var holderParameters = new List<object?> { holderId };
            var found = await RecordDb.RowsAsync(db, $"SELECT TOP (1) {RecordSql.Column(holderType, nameField)} FROM {RecordSql.Quoted(holderType.Key)} WHERE {RecordSql.Sys(holderType, "id")} = @p0;", holderParameters, ["name"], ct);
            if (found.Count > 0) typedHolder = EntityJson.Show(RecordValues.Shown(found[0]["name"]));
        }
        return typedHolder;
    }

    /// <summary>The rows of one source that match; a source the reader may not read gives none, the others still answer.</summary>
    private static async Task SourceAsync(IServiceProvider services, PEMSDbContext db, GridDataRequest request, JsonObject s, Look look, Func<string, string?> asked, List<Dictionary<string, object?>> rows, HashSet<string> seen, CancellationToken ct)
    {
        var gateParameters = new Dictionary<string, string?>(StringComparer.Ordinal) { ["recordType"] = EntityJson.Str(s["recordType"]), ["allRows"] = IsBool(s["allRows"]) && s["allRows"]!.GetValue<bool>() ? "true" : null };
        var (type, may) = await RecordAccess.ReadGateAsync(services, gateParameters, request.Roles, ct);
        if (type is null) throw new GridQueryException("unknown record type");
        if (!may) return;   // a source the reader may not read gives no row; the others still answer
        var hidden = type.HiddenFrom(request.Roles);
        var codes = (s["codes"] as JsonObject ?? []).Select(c => (Name: c.Key, Field: EntityJson.Str(c.Value)!)).Where(c => !hidden.Contains(c.Field)).ToList();
        var texts = look.Has ? (s["texts"] as JsonObject ?? []).Select(t => (Name: t.Key, Field: EntityJson.Str(t.Value)!)).Where(t => !hidden.Contains(t.Field)).ToList() : [];
        var compare = (s["compare"] as JsonObject)?.ToDictionary(c => c.Key, c => (IReadOnlyCollection<string>)(c.Value as JsonArray ?? []).Select(EntityJson.Str).OfType<string>().ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);
        var codeField = EntityJson.Str(s["code"])!;
        var lookups = (s["lookups"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        var lookupNames = lookups.Select(l => EntityJson.Str(l["name"])).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var rowHolder = Names(s["holder"]) ?? [];
        var columns = (s["columns"] as JsonObject ?? []).ToDictionary(c => c.Key, c => ColumnNames(c.Value) ?? [], StringComparer.Ordinal);
        var joined = (s["columns"] as JsonObject ?? []).Where(c => c.Value is JsonObject).ToDictionary(c => c.Key, c => EntityJson.Str(c.Value!["separator"]) ?? " ", StringComparer.Ordinal);   // SCRUM-1067
        // the fields read: the codes, the texts, the lookup fields and every field a column or the holder names
        var fields = new[] { codeField }.Concat(codes.Select(c => c.Field)).Concat(texts.Select(t => t.Field)).Concat(lookups.Select(l => EntityJson.Str(l["field"])).OfType<string>())
            .Concat(rowHolder.Concat(columns.Values.SelectMany(n => n)).Where(n => !lookupNames.Contains(n))).Distinct(StringComparer.Ordinal).ToList();
        if (fields.FirstOrDefault(f => RecordFields.Of(type, f) is null) is { } unknown) throw new GridQueryException($"'{unknown}' is not a field of {type.Key}.");
        if (hidden.Contains(codeField)) return;

        var parameters = new List<object?>();
        var filter = new RecordFilter(type, parameters);
        if (gateParameters["allRows"] is null) RecordRowAccess.Apply(filter, type, request.Roles, request.UserName);
        filter.Fixed(await RecordWhere.PrepareAsync(services, filter, type, s["where"] as JsonObject, asked, ct), request.UserName);
        var narrow = Narrow(filter, type, codes, texts, compare, look);
        if (narrow.Count == 0) return;
        filter.Add("(" + string.Join(" OR ", narrow) + ")");
        if (look.Except is { } except && IsBool(s["except"]) && s["except"]!.GetValue<bool>()) filter.Add($"{RecordSql.Sys(type, "id")} <> {filter.Param(except)}");
        var order = EntityJson.Str(s["order"]) is { } orderField && RecordFields.Of(type, orderField) is not null && !hidden.Contains(orderField)
            ? RecordSql.Column(type, orderField) + (IsBool(s["descending"]) && s["descending"]!.GetValue<bool>() ? " DESC" : "") + ", " : "";
        var top = look.Has ? look.Max * 3 : Math.Max(look.Max, 100);
        var sql = $"SELECT TOP ({top.ToString(CultureInfo.InvariantCulture)}) {RecordSql.Sys(type, "id")}, {string.Join(", ", fields.Select(f => hidden.Contains(f) ? "NULL" : RecordSql.Column(type, f)))} "
            + $"FROM {RecordSql.Quoted(type.Key)}{filter.Sql} ORDER BY {order}{RecordSql.Sys(type, "id")};";
        var read = (await RecordDb.RowsAsync(db, sql, parameters, ["id", .. fields], ct)).Select(r => new Dictionary<string, object?>(r, StringComparer.Ordinal)).ToList();
        if (lookups.Count > 0) await RecordLookups.ApplyAsync(services, db, type, read, new JsonArray(lookups.Select(l => l.DeepClone()).ToArray()).ToJsonString(), request.Roles, request.UserName, request.Culture, ct);
        var own = new List<string>();
        foreach (var row in read)
        {
            var code = Text(row, codeField) ?? "";
            var ownCode = code.Trim().ToUpperInvariant();
            own.Add(ownCode);
            if (ownCode.Length > 0 && seen.Contains(ownCode)) continue;
            if (CodeMatches.Classify(look.Has, codes.Select(c => (c.Name, Text(row, c.Field))).ToList(), look.Forms, compare, texts.Select(t => (t.Name, Text(row, t.Field))).ToList(), look.Text) is not { } hit) continue;
            var answer = new Dictionary<string, object?>(StringComparer.Ordinal)
                { ["source"] = EntityJson.Str(s["name"]), ["id"] = RecordLookups.Id(row["id"]), ["code"] = code, ["matchedOn"] = hit.On, ["match"] = hit.Match };
            if (look.Holds) answer["holder"] = CodeMatches.Holder(look.Holder, First(row, rowHolder));
            foreach (var (column, names) in columns) answer[column] = joined.TryGetValue(column, out var separator) ? Joined(row, names, separator) : First(row, names)?.Trim() ?? "";
            rows.Add(answer);
        }
        seen.UnionWith(own.Where(c => c.Length > 0));
    }

    /// <summary>The conditions that find a row by one of its codes or, for a typed text, by one of its texts.</summary>
    private static List<string> Narrow(RecordFilter filter, RecordType type, List<(string Name, string Field)> codes, List<(string Name, string Field)> texts, Dictionary<string, IReadOnlyCollection<string>>? compare, Look look)
    {
        var narrow = new List<string>();
        foreach (var (name, field) in codes)
            foreach (var (probe, form) in look.Forms)
                if (compare is null || !compare.TryGetValue(probe, out var compared) || compared.Contains(name))
                    narrow.Add($"{CodeMatches.Stored(RecordSql.Column(type, field))} {(look.Has ? "LIKE " + filter.Param("%" + form + "%") : "= " + filter.Param(form))}");
        if (look.Text is not null) foreach (var (_, field) in texts) narrow.Add($"UPPER({RecordSql.Column(type, field)}) LIKE {filter.Param(RecordSql.Like(look.Text, true, true))} ESCAPE '\\'");
        return narrow;
    }

    private static string? Text(Dictionary<string, object?> row, string name) => row.GetValueOrDefault(name) is { } value && EntityJson.Show(RecordValues.Shown(value)) is { Length: > 0 } text ? text : null;
    private static string? First(Dictionary<string, object?> row, IEnumerable<string> names) => names.Select(n => Text(row, n)).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));

    private static string Joined(Dictionary<string, object?> row, IEnumerable<string> names, string separator) => string.Join(separator, names.Select(n => Text(row, n)?.Trim()).Where(t => !string.IsNullOrEmpty(t)));
}
