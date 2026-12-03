using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>
/// The labels of lookup fields in read rows (SCRUM-34, SCRUM-1006; shared by the record grid and, SCRUM-1028, the record aggregate). A data source lists
/// <c>"lookups": [ { "name": "categoryName", "field": "categoryId", "label": "title" } ]</c>: every row gets a column <c>name</c> with the <c>label</c> of the row
/// its lookup field <c>field</c> points to. The target is a record type (read with its own rights; a row of it the user may not see gives no label, SCRUM-1005) or a
/// platform entity of the catalog (<c>entity:Employee</c>, read with the entity's read rights). A value that is not a row id gives no label.
/// </summary>
public static class RecordLookups
{
    /// <summary>A label of a lookup: a field of the target record type, or (SCRUM-1006) a readable property of a platform entity such as Name.</summary>
    public static readonly System.Text.RegularExpressions.Regex Label = new("^[A-Za-z][A-Za-z0-9]{0,63}$", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>The most distinct ids labelled in one read.</summary>
    public const int MaxIds = 500;

    /// <summary>Checks <c>parameters.lookups</c>: each names a field among <paramref name="fields"/> (<paramref name="among"/> says which list, for the message).</summary>
    public static void Check(JsonObject? parameters, IEnumerable<string> fields, string among, List<DefinitionFieldError> errors)
    {
        if (parameters?["lookups"] is not { } node) return;
        if (node is not JsonArray lookups) { errors.Add(new("/lookups", "wrong-type", "Def_Err_Type", "lookups is a list.")); return; }
        for (var i = 0; i < lookups.Count; i++)
            if (lookups[i] is not JsonObject l || string.IsNullOrWhiteSpace(EntityJson.Str(l["name"])) || !fields.Contains(EntityJson.Str(l["field"]) ?? "") || !Label.IsMatch(EntityJson.Str(l["label"]) ?? ""))
                errors.Add(new($"/lookups/{i}", "wrong-lookup", "Def_Err_Type", $"A lookup is {{ name, field (a lookup field among the {among}), label (a field of the target, or a readable property of a platform entity) }}."));
    }

    /// <summary>The row id a read value holds: a whole number, also as text (a group value of an aggregate); otherwise null.</summary>
    public static int? Id(object? value) => value switch
    {
        int i => i,
        long l when l is > 0 and <= int.MaxValue => (int)l,
        short s => s,
        decimal d when d == decimal.Truncate(d) && d is > 0 and <= int.MaxValue => (int)d,
        string s when int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var n) => n,
        _ => null,
    };

    /// <summary>Adds the label columns of <paramref name="lookupsJson"/> (the JSON text of the lookups parameter) to <paramref name="rows"/>.</summary>
    public static async Task ApplyAsync(IServiceProvider services, PEMSDbContext db, RecordType type, IReadOnlyList<Dictionary<string, object?>> rows, string? lookupsJson,
        IReadOnlyCollection<string> roles, string? userName, string culture, CancellationToken ct)
    {
        if (rows.Count == 0 || JsonNode.Parse(lookupsJson ?? "[]") is not JsonArray lookups) return;
        foreach (var l in lookups.OfType<JsonObject>())
        {
            var column = EntityJson.Str(l["name"])!;
            var source = type.Field(EntityJson.Str(l["field"]));
            var label = EntityJson.Str(l["label"]) ?? "";
            if (source?.Type != "lookup") throw new GridQueryException($"The lookup '{column}' is not set up.");
            var ids = rows.Select(r => Id(r.GetValueOrDefault(source.Name))).OfType<int>().Distinct().Take(MaxIds).ToList();
            Dictionary<int, object?>? labels;
            if (RecordEntityLookups.EntityName(source.Target) is { } entityName)
                // SCRUM-1006: the label of a platform entity, read through the catalog with the entity's own read rights
                labels = await RecordEntityLookups.LabelsAsync(services, entityName, label, ids, roles, ct);
            else
            {
                var target = await services.GetRequiredService<RecordTypeRegistry>().GetAsync(source.Target, ct);
                if (target is null || RecordFields.Of(target, label) is null) throw new GridQueryException($"The lookup '{column}' is not set up.");
                labels = await RecordAccess.CanReadAsync(services, target, roles, ct) ? await LabelsAsync(db, target, label, ids, roles, userName, culture, ct) : null;
            }
            foreach (var row in rows) row[column] = labels is not null && Id(row.GetValueOrDefault(source.Name)) is { } id ? labels.GetValueOrDefault(id) : null;
        }
    }

    private static async Task<Dictionary<int, object?>> LabelsAsync(PEMSDbContext db, RecordType target, string label, IReadOnlyList<int> ids, IReadOnlyCollection<string> roles, string? userName, string culture, CancellationToken ct)
    {
        var labels = new Dictionary<int, object?>();
        if (ids.Count == 0) return labels;
        var p = ids.Cast<object?>().ToList();
        var inList = string.Join(", ", ids.Select((_, i) => "@p" + i.ToString(CultureInfo.InvariantCulture)));
        // SCRUM-1005: a row of the target the user may not see gives no label
        var visible = RecordRowAccess.Condition(target, roles, userName, v => { p.Add(v); return "@p" + (p.Count - 1).ToString(CultureInfo.InvariantCulture); }) is { } rc ? " AND " + rc : "";
        var found = await RecordDb.RowsAsync(db, $"SELECT [Id], {RecordFields.Shown(target, label, culture)} FROM {RecordSql.Quoted(target.Key)} WHERE [Id] IN ({inList}){visible};", p, ["id", "label"], ct);
        foreach (var f in found) labels[(int)f["id"]!] = RecordValues.Shown(f["label"]);
        return labels;
    }
}
