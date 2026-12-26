using System.Text.Json.Nodes;
using PEMS.Application.Grids;

namespace PEMS.Web.Definitions;

// SCRUM-1086 (ERP finish B3): the user's filter and sort of a record grid by a lookup column, by its name:
//   "lookups": [ { "name": "categoryName", "field": "category", "label": "title" } ]      a facet or a column filter categoryName = "Pumps", a sort by categoryName
// The value compared is the one the column shows: one label (not a template, a path or a set of columns) of the row the lookup points to. It is refused, as before, for a label the reader may not
// see: a target model whose read right, field right or row access keeps something from the reader, and an entity the model does not label itself (labelWith: model).
public static class RecordLabelColumns
{
    /// <summary>The lookup column of <paramref name="lookups"/> a filter or sort names, when it shows one plain label of a looked-up row.</summary>
    public static (string Field, string Label)? Of(JsonArray? lookups, string name, string culture)
        => (lookups ?? []).OfType<JsonObject>().FirstOrDefault(l => string.Equals(EntityJson.Str(l["name"]), name, StringComparison.OrdinalIgnoreCase)) is { } found
           && EntityJson.Str(found["field"]) is { } field && !RecordLookupPaths.IsPath(found[RecordLookupPaths.Property]) && found[RecordLookupVia.Property] is null && found["columns"] is null && found["visibleAs"] is null && found["via"] is null
           && RecordLookups.LabelFor(found["label"], culture) is { Length: > 0 } label && !EntityLabel.IsTemplate(label) ? (field, label) : null;

    /// <summary>The SQL value of the column for the rows of <paramref name="type"/>; null when the grid has no such column or the reader may not see every label of it.</summary>
    public static async Task<string?> SqlAsync(IServiceProvider services, RecordType type, JsonArray? lookups, string name, IReadOnlyCollection<string> readable, IReadOnlyCollection<string> roles, string culture, CancellationToken ct)
    {
        if (Of(lookups, name, culture) is not { } column || !readable.Contains(column.Field) || type.Field(column.Field) is not { Type: "lookup", Target: { } targetKey } lookup)
            return null;
        if (RecordEntityLookups.EntityName(targetKey) is { } entity)
            return ModelLabelWith.Covers(lookup, entity, column.Label) ? RecordGridProvider.EntityLabelOrderSql(type, column.Field, column.Label) : null;
        // SCRUM-1364: the target is read under the permission the lookup names, when it names one; SCRUM-1398: or by a grant of the target that covers the label, as the column shows it
        var part = lookups!.OfType<JsonObject>().First(l => string.Equals(EntityJson.Str(l["name"]), name, StringComparison.OrdinalIgnoreCase));
        if (!RecordSql.IsModelKey(targetKey, out _, out _) || await services.GetRequiredService<RecordTypeRegistry>().GetAsync(targetKey, ct) is not { } model
            || await RecordFieldGrants.ReaderAsync(services, model, part, [column.Label], roles, ct) is not { RowAccess: null } target
            || RecordFields.Of(target, column.Label) is not { IsText: true } || target.HiddenFrom(roles).Contains(column.Label)) return null;
        return RecordGridProvider.LabelOrderSql(type, column.Field, target, column.Label, culture);
    }

    /// <summary>The condition of a filter on the text value <paramref name="sql"/>, with the text operators of a grid filter.</summary>
    public static string Condition(string sql, GridFilter f, Func<object?, string> param)
    {
        var text = f.Value.Trim();
        switch (f.Op)
        {
            case "eq": return $"LOWER({sql}) = LOWER({param(text)})";
            case "ne": return $"({sql} IS NULL OR LOWER({sql}) <> LOWER({param(text)}))";
            case "" or "contains" or "startsWith" or "endsWith": return $"{sql} LIKE {param(RecordSql.Like(text, f.Op != "startsWith", f.Op != "endsWith"))} ESCAPE '\\'";
            case "empty": return $"({sql} IS NULL OR {sql} = N'')";
            case "in":
                var items = f.Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (items.Length is 0 or > RecordFilter.MaxListed) throw new GridQueryException($"in takes 1 to {RecordFilter.MaxListed} values.");
                return $"{sql} IN ({string.Join(", ", items.Select(i => param(i)))})";
            default: throw new GridQueryException($"'{f.Op}' is not a filter operator of a text column.");
        }
    }
}
