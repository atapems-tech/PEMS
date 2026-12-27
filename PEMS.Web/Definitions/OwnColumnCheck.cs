using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>
/// two models over one old table share its columns, and so a column of their own with the same slug too. That is what both mean while they agree on its type; a
/// draft that names another type than a published model over the same table is refused, or one of them would read the values of the other wrong.
/// </summary>
public sealed class OwnColumnCheck(EntityCatalog catalog, IDefinitionStore store) : IDefinitionKeyedCheck
{
    public string Kind => SlugKinds.Model;

    public async Task<IReadOnlyList<DefinitionFieldError>> CheckAsync(string appKey, string key, string payloadJson, CancellationToken ct = default)
    {
        if (Own(new PublishedDefinition(Kind, key, appKey, 0, payloadJson, "")) is not { } mine) return [];
        var errors = new List<DefinitionFieldError>();
        foreach (var other in (await store.ListPublishedAsync(Kind, appKey, ct)).Where(o => o.Key != key))
        {
            if (Own(other) is not { } theirs || !string.Equals(theirs.Table, mine.Table, StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var field in mine.Fields.Where(f => theirs.Fields.Any(t => t.Slug == f.Slug && (t.Type != f.Type || t.SqlType != f.SqlType))))
                errors.Add(new($"/fields/{Place(mine, field.Slug)}", "taken", "Def_Err_Type",
                    $"The model {other.Key} has a field '{field.Slug}' of another type in the same table. Use another slug, or retire the field there first.",
                    $"مدل {other.Key} در همین جدول فیلد «{field.Slug}» را با نوع دیگری دارد. شناسه دیگری به کار ببرید یا نخست آن فیلد را آنجا بازنشسته کنید."));
        }
        return errors;
    }

    private static int Place(ModelTable model, string field)
        => (model.Payload!["fields"] as JsonArray ?? []).TakeWhile(f => Str((f as JsonObject)?["slug"]) != field).Count();

    /// <summary>The model with its own columns and the table they stand in; null for a model without any.</summary>
    private ModelTable? Own(PublishedDefinition definition)
    {
        if (!definition.PayloadJson.Contains("\"adopt\"", StringComparison.Ordinal) || RecordWhere.Model is not { } model) return null;
        ModelTable? table;
        try { table = ModelTable.From(definition); }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { return null; }   // the kind's own check says it
        if (table is not { Adopted: true, Fields.Count: > 0 } || ModelRecords.Parse(table.Module, table.Slug, table.Payload!) is not { } type) return null;
        return ModelAdoptions.Resolve(type, catalog, model, new HashSet<string>()).Table is { } resolved ? table with { Store = resolved } : null;
    }
}
