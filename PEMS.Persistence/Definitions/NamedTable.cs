using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Seed;

namespace PEMS.Persistence.Definitions;

/// <summary>A table a definition names by a word (<c>"entity": "Equipment"</c>): the one of the class of the application with that name, else the one of the
/// shipped model over it, else a table no model holds (<see cref="OldTargets.BareTables"/>).</summary>
/// <param name="Key">The key when it is one column.</param>
/// <param name="Columns">The columns known without the database, with their types; a secret one is never among them. What the table really has is asked by
/// <see cref="TableRows"/>.</param>
public sealed record NamedTable(string Name, string Schema, string Table, string? Key, IReadOnlyDictionary<string, Type> Columns)
{
    /// <summary>The table that holds the first part of each row, under the same key.</summary>
    public NamedTable? Base { get; init; }

    /// <summary>The value of a column of a new row that names none, as the field of the model says it.</summary>
    public IReadOnlyDictionary<string, string> Defaults { get; init; } = new Dictionary<string, string>();

    private static readonly Lazy<IReadOnlyDictionary<string, NamedTable>> Held = new(Read);

    /// <summary>The tables of the shipped models and the ones no model holds, by their word; one with a class of the application is not among them.</summary>
    public static IReadOnlyDictionary<string, NamedTable> WithoutClass => Held.Value;

    public static NamedTable? Of(IModel model, string? name)
        => name is null ? null : ClassOf(model, name) is { } type ? OfClass(name, type) : Held.Value.GetValueOrDefault(name);

    /// <summary>The mapped class of the application with this name that has a table.</summary>
    public static IEntityType? ClassOf(IModel? model, string? name)
        => model?.GetEntityTypes().FirstOrDefault(t => !t.IsOwned() && !t.HasSharedClrType && t.ClrType.Name == name && t.GetTableName() is not null);

    private static NamedTable OfClass(string name, IEntityType type)
    {
        var store = StoreObjectIdentifier.Table(type.GetTableName()!, type.GetSchema());
        var columns = type.GetProperties().Where(p => !p.IsSecret()).Select(p => (Name: p.GetColumnName(store), p.ClrType)).Where(p => p.Name is not null);
        return new(name, store.Schema ?? "dbo", store.Name, type.FindPrimaryKey() is { Properties: [var key] } ? key.GetColumnName(store) : null,
            columns.ToDictionary(p => p.Name!, p => p.ClrType, StringComparer.Ordinal))
        {
            Base = type.BaseType is { } parent && parent.GetTableName() is { } first && first != type.GetTableName()
                ? OfClass(parent.ClrType.Name, parent) : null,
        };
    }

    private static Dictionary<string, NamedTable> Read()
    {
        var models = ShippedDefinitionFiles.OfKind(Path.Combine(AppContext.BaseDirectory, SystemDefinitionSeeder.FolderName), "model")
            .Where(d => d.Payload["adopt"]?["table"] is JsonObject).ToDictionary(d => d.Key, d => d.Payload, StringComparer.Ordinal);
        var words = models.Where(m => Str(m.Value["adopt"]!["entity"]) is not null).OrderBy(m => m.Key, StringComparer.Ordinal)
            .Select(m => (Word: Str(m.Value["adopt"]!["entity"])!, Model: m.Key));
        var classes = typeof(PEMSDbContext).GetProperties().Where(p => p.PropertyType.IsGenericType).Select(p => p.PropertyType.GetGenericArguments()[0].Name)
            .ToHashSet(StringComparer.Ordinal);
        var tables = new Dictionary<string, NamedTable>(StringComparer.Ordinal);
        foreach (var (word, model) in OldTargets.ModelsByWord.Select(w => (Word: w.Key, Model: w.Value)).Concat(words))
            if (!classes.Contains(word) && !tables.ContainsKey(word) && models.TryGetValue(model, out var payload))
                tables[word] = OfModel(word, payload, models.Values);
        foreach (var (word, bare) in OldTargets.BareTables.Where(b => !classes.Contains(b.Key)))
        {
            var columns = bare.Columns.ToDictionary(c => c.Key, c => TypeOf(c.Value), StringComparer.Ordinal);
            if (bare.Key is { } key) columns[key] = typeof(int);
            tables.TryAdd(word, new(word, "dbo", bare.Name, bare.Key, columns));
        }
        return tables;
    }

    /// <summary>The table of a model, with the columns of every model over the same table.</summary>
    private static NamedTable OfModel(string word, JsonObject payload, IEnumerable<JsonObject> models)
    {
        var table = (JsonObject)payload["adopt"]!["table"]!;
        static string Place(JsonNode? of) => $"{Str(of?["schema"]) ?? "dbo"}.{Str(of?["name"])}";
        var columns = new Dictionary<string, Type>(StringComparer.Ordinal) { [Str(table["key"])!] = typeof(int) };
        foreach (var (name, type) in models.Where(m => Place(m["adopt"]!["table"]) == Place(table)).SelectMany(ColumnsOf)) columns.TryAdd(name, type);
        var first = (table["base"]?["columns"] as JsonArray ?? []).Select(Str).OfType<string>().ToHashSet(StringComparer.Ordinal);
        Dictionary<string, Type> Part(bool inBase) => columns.Where(c => first.Contains(c.Key) == inBase).ToDictionary(StringComparer.Ordinal);
        return new(word, Str(table["schema"]) ?? "dbo", Str(table["name"])!, Str(table["key"]), Part(inBase: false))
        {
            Base = table["base"] is JsonObject b ? new(word, Str(b["schema"]) ?? "dbo", Str(b["name"])!, Str(b["key"]), Part(inBase: true)) : null,
            Defaults = DefaultsOf(payload),
        };
    }

    private static IEnumerable<(string Name, Type Type)> ColumnsOf(JsonObject payload)
    {
        var types = Fields(payload).ToDictionary(f => Str(f["slug"])!, f => TypeOf(Str(f["type"])), StringComparer.Ordinal);
        foreach (var (slug, column) in payload["adopt"]!["columns"] as JsonObject ?? [])
            if ((Str(column) ?? (column?["child"] is null && column?["links"] is null ? Str(column?["column"]) : null)) is { } name)
                yield return (name, types.GetValueOrDefault(slug) ?? typeof(string));
            else if (Str(column?["id"]) is { } id)
            {
                yield return (id, typeof(int?));
                if (Str(column?["type"]) is { } type) yield return (type, typeof(string));
            }
        foreach (var (slug, column) in payload["adopt"]!["system"] as JsonObject ?? [])
            if (Str(column) is { } name && slug != "row-version")
                yield return (name, slug == "id" ? typeof(int) : slug == "is-active" ? typeof(bool)
                    : slug.EndsWith("-at", StringComparison.Ordinal) ? typeof(DateTime) : typeof(string));
    }

    private static Dictionary<string, string> DefaultsOf(JsonObject payload)
    {
        var defaults = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in Fields(payload))
            if (AsText(field["default"]) is { } given && !given.StartsWith('$') && field["default"] is JsonValue)
                switch (payload["adopt"]!["columns"]?[Str(field["slug"])!])
                {
                    case JsonValue plain when Str(plain) is { } column: defaults[column] = given; break;
                    case JsonObject mapped when Str(mapped["column"]) is { } column && mapped["child"] is null && mapped["links"] is null:
                        defaults[column] = Str(mapped["values"]?[given]) ?? given; break;
                }
        return defaults;
    }

    private static IEnumerable<JsonObject> Fields(JsonObject payload)
        => (payload["fields"] as JsonArray ?? []).OfType<JsonObject>().Where(f => Str(f["slug"]) is not null);

    private static Type TypeOf(string? field) => field switch
    {
        "number" or "lookup" => typeof(int?),
        "decimal" => typeof(decimal?),
        "bool" => typeof(bool),
        "date" or "datetime" => typeof(DateTime?),
        _ => typeof(string),
    };
}
