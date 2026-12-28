using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Logging;
using PEMS.Application.Definitions;
using PEMS.Persistence.Identity;

namespace PEMS.Persistence.Definitions;

/// <summary>The models a customer made or changed, as this version reads them: an adoption that named a class only names its table and columns, and a field of
/// the type <c>reference</c> is a plain field on its column. No column and no value is touched, and the start report tells each one.</summary>
public sealed class ModelTablesStep() : ConversionStep("model-tables")
{
    private const string Reference = "reference";
    private const int ReferenceLength = 160;   // target/id, as its column was made

    protected override async Task<string> ConvertAsync(CancellationToken ct)
    {
        var rows = (await OfCustomersAsync(ct)).Where(d => d.Kind == SlugKinds.Model).ToList();
        var changed = 0;
        foreach (var def in rows)
            foreach (var version in def.Versions)
            {
                if (ServedDefinitions.Parse(version.PayloadJson) is not { } payload) continue;
                var told = new List<string>();
                Read(payload, Db.Model, told);
                if (told.Count > 0 && Write(version, payload.ToJsonString())) changed++;
                if (version.DefinitionVersionId == def.PublishedVersionId)
                    foreach (var line in told) Log?.LogWarning("Conversion {Step}: {Kind} {Key}: {Line}", Name, def.Kind, def.Key, line);
            }
        await SaveAsync(ct);
        return $"{rows.Count} model(s) read, {changed} version(s) changed.";
    }

    /// <summary>Changes <paramref name="payload"/> to what this version reads; <paramref name="told"/> gets a line for each change and for what it cannot
    /// change.</summary>
    public static void Read(JsonObject payload, IModel model, ICollection<string> told)
    {
        var storage = payload["storage"] as JsonObject;
        foreach (var field in (payload["fields"] as JsonArray ?? []).OfType<JsonObject>().Where(f => Str(f["type"]) == Reference)) Plain(field, storage, told);
        foreach (var (slug, entry) in storage?["changed"] as JsonObject ?? []) if (entry is JsonObject change) Plain(change, slug, told);
        if (storage?["adopt"] is JsonObject adopt && adopt["table"] is null && Str(adopt["entity"]) is { } entity)
            Named(adopt, entity, payload, model, told);
    }

    /// <summary>A reference on the id column of an old table is that number; one in a column of its own keeps its text <c>target/id</c>, which is no number.
    /// The right to edit the row it points to went with the type, so only an administrator writes it from now on.</summary>
    private static void Plain(JsonObject field, JsonObject? storage, ICollection<string> told)
    {
        var slug = Str(field["slug"]) ?? "";
        var columns = (storage?["adopt"] as JsonObject)?["columns"] as JsonObject;
        var id = IdOf(columns?[slug]);
        foreach (var gone in new[] { "targets", "targetLabel", "required", "default" }) field.Remove(gone);
        field["type"] = id is null ? "text" : "number";
        if (id is null) field["maxLength"] = ReferenceLength; else columns![slug] = id;
        field["write"] = new JsonArray(SystemRoles.SystemAdmin);
        told.Add($"the field '{slug}' was of the type reference; it is shown as {(id is null ? "a text" : $"the number of the column {id}")}, "
            + "its values stay, and only an administrator writes it.");
    }

    /// <summary>The same for the type a field had before a change of its type.</summary>
    private static void Plain(JsonObject change, string slug, ICollection<string> told)
    {
        var id = IdOf(change["from"]);
        var was = Str(change["from"]) == Reference || Str(change["type"]) == Reference;
        if (id is null && !was) return;
        if (Str(change["from"]) == Reference) change["from"] = "text";
        if (id is not null) change["from"] = id;
        if (change["type"] is not null) change["type"] = id is null ? "text" : "number";
        told.Add($"the field '{slug}' was of the type reference before its type changed; its values are read as {(id is null ? "text" : "numbers")}.");
    }

    /// <summary>The id column of <c>{ id, type, types }</c>, the two columns of a reference.</summary>
    private static string? IdOf(JsonNode? column) => column is JsonObject map && map["child"] is null && map["links"] is null ? Str(map["id"]) : null;

    /// <summary>Writes the table of the class <paramref name="entity"/> and the column of each property the adoption names. One that cannot be read whole stays
    /// as it is, and is refused as before.</summary>
    private static void Named(JsonObject adopt, string entity, JsonObject payload, IModel model, ICollection<string> told)
    {
        if (NamedTable.WithoutClass.GetValueOrDefault(entity) is { } held && Without(held, Str(adopt["base"]), model) is { } named)
        {
            adopt["table"] = named;
            adopt.Remove("base");
            told.Add($"its adoption named the class {entity} only; it names the table {held.Table} now.");
            return;
        }
        var type = NamedTable.ClassOf(model, entity);
        var parent = adopt["base"] is null ? null : type?.BaseType;
        if (type is null || type.FindPrimaryKey() is not { } key || adopt["base"] is not null && parent?.GetTableName() is null)
        {
            told.Add($"its adoption names the class {entity} and no table, and the class has none here; name its table to read it.");
            return;
        }
        var (own, inherited) = (Store(type), parent is null ? (StoreObjectIdentifier?)null : Store(parent));
        var missing = new List<string>();
        var now = adopt.DeepClone().AsObject();
        var changed = (payload["storage"] as JsonObject)?["changed"]?.DeepClone() as JsonObject;
        AdoptedColumns.WriteOut(now, payload["fields"], changed);   // a field that is not written has the property of its name
        var given = adopt["columns"] as JsonObject ?? [];
        var columns = new JsonObject();
        foreach (var (slug, map) in now["columns"]!.AsObject())
            if (Translated(map) is var column && (given.ContainsKey(slug) || Str(column) != Str(map))) columns[slug] = column;
        var system = new JsonObject((now["system"] as JsonObject ?? []).Select(p => KeyValuePair.Create(p.Key, Translated(p.Value))));
        foreach (var change in (changed ?? []).Select(c => c.Value).OfType<JsonObject>())
            if (change["from"] is JsonObject || type.FindProperty(Str(change["from"]) ?? "") is not null) change["from"] = Translated(change["from"]);
        if (missing.Count > 0)
        {
            told.Add($"its adoption names the class {entity} and no table, and {string.Join(", ", missing)} is no column of it; name its table to read it.");
            return;
        }
        adopt["table"] = TableOf(type, own, key.Properties[0]);
        if (parent is not null && inherited is { } store) adopt["table"]!["base"] = BaseOf(type, own, parent, store);
        adopt.Remove("base");
        if (columns.Count > 0) adopt["columns"] = columns;
        if (adopt["system"] is not null) adopt["system"] = system;
        if (changed is not null) payload["storage"]!["changed"] = changed;
        told.Add($"its adoption named the class {entity} only; it names the table {own.Name} now.");

        JsonNode? Translated(JsonNode? map)
        {
            if (Str(map) is { } property) return Column(property);
            if (map is not JsonObject o || o["child"] is not null || Str(o["column"]) is not { } column) return map?.DeepClone();
            var read = o.DeepClone().AsObject();
            read["column"] = Column(column);
            return read;
        }

        string Column(string property)
        {
            var found = type.FindProperty(property);
            if ((found?.GetColumnName(own) ?? (inherited is { } store ? found?.GetColumnName(store) : null)) is { } column) return column;
            missing.Add(property);
            return property;
        }
    }

    /// <summary>The table of the class above, with the columns that only it holds.</summary>
    private static JsonObject BaseOf(IEntityType type, StoreObjectIdentifier own, IEntityType parent, StoreObjectIdentifier store)
    {
        var table = TableOf(parent, store, type.FindPrimaryKey()!.Properties[0]);
        var held = type.GetProperties().Select(p => p.GetColumnName(own)).OfType<string>().ToHashSet(StringComparer.Ordinal);
        table["columns"] = new JsonArray(parent.GetProperties().Select(p => p.GetColumnName(store)).OfType<string>().Where(c => !held.Contains(c))
            .Order(StringComparer.Ordinal).Select(c => (JsonNode?)c).ToArray());
        return table;
    }

    /// <summary>The table of a class this version no longer has; each of its properties had the name of its column, so the columns stand as they are. Null for
    /// one without a key of one column, or whose base has no table.</summary>
    private static JsonObject? Without(NamedTable held, string? parent, IModel model)
    {
        if (held.Key is null || parent is not null && held.Base is null) return null;
        var table = TableOf(held);
        if (parent is null) return table;
        var first = TableOf(held.Base!);
        first["columns"] = new JsonArray((NamedTable.Of(model, parent) ?? held.Base!).Columns.Keys.Where(c => !held.Columns.ContainsKey(c))
            .Order(StringComparer.Ordinal).Select(c => (JsonNode?)c).ToArray());
        table["base"] = first;
        return table;
    }

    private static JsonObject TableOf(NamedTable named)
    {
        var table = new JsonObject { ["name"] = named.Table, ["key"] = named.Key };
        if (named.Schema != "dbo") table["schema"] = named.Schema;
        return table;
    }

    private static StoreObjectIdentifier Store(IEntityType type) => StoreObjectIdentifier.Table(type.GetTableName()!, type.GetSchema());

    private static JsonObject TableOf(IEntityType type, StoreObjectIdentifier store, IProperty key)
    {
        var table = new JsonObject { ["name"] = store.Name, ["key"] = type.FindProperty(key.Name)?.GetColumnName(store) ?? key.Name };
        if (store.Schema is { } schema and not "dbo") table["schema"] = schema;
        return table;
    }
}
