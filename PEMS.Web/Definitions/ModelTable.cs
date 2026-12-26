using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore.Metadata;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>One field of a model: a nullable column named by its slug.</summary>
public sealed record ModelField(string Slug, string Type, int? MaxLength, bool Multiline, int Precision, int Scale)
{
    public string SqlType => RecordSql.SqlTypeOf(Type, MaxLength, Multiline, Precision, Scale);

    /// <summary>SCRUM-1270: the slugs of a choice field's choices (empty for other fields).</summary>
    public IReadOnlyList<string> Choices { get; init; } = [];

    /// <summary>SCRUM-1418: the choices with their titles, by which a text finds its choice when the type changes.</summary>
    public IReadOnlyList<(string Slug, string En, string Fa)> Titles { get; init; } = [];

    /// <summary>SCRUM-1418: the model or entity a lookup points to.</summary>
    public string? Target { get; init; }
}

/// <summary>An index of a model on field slugs (system columns included).</summary>
public sealed record ModelIndex(IReadOnlyList<string> Fields, bool Unique);

/// <summary>A model as the schema sees it: its module, its slug, its fields and indexes, and the published version (for the ledger).</summary>
public sealed record ModelTable(string Module, string Slug, IReadOnlyList<ModelField> Fields, IReadOnlyList<ModelIndex> Indexes, int Version = 0)
{
    /// <summary>The model of a published <c>model</c> definition (key <c>m.x</c>); null for a key that is not a slug address or a payload that is not an object.</summary>
    public static ModelTable? From(PublishedDefinition definition)
    {
        if (!PEMS.Application.Definitions.Slug.TryParseKey(SlugKinds.Model, definition.Key, out var module, out _, out var slug)) return null;
        JsonObject? root;
        try { root = JsonNode.Parse(definition.PayloadJson) as JsonObject; }
        catch (JsonException) { return null; }
        return root is null ? null : Parse(module, slug, root, definition.VersionNumber);
    }

    public static ModelTable Parse(string module, string slug, JsonObject payload, int version = 0)
    {
        static int? Int(JsonNode? n) => n is JsonValue v && v.TryGetValue<int>(out var i) ? i : null;
        var fields = (payload["fields"] as JsonArray ?? []).OfType<JsonObject>()
            .Select(f => new ModelField(KindChecks.Str(f["slug"]) ?? "", KindChecks.Str(f["type"]) ?? "text", Int(f["maxLength"]), f["multiline"] is JsonValue m && m.TryGetValue<bool>(out var ml) && ml,
                Int(f["precision"]) ?? 18, Int(f["scale"]) ?? 2)
            {
                Choices = (f["choices"] as JsonArray ?? []).OfType<JsonObject>().Select(c => KindChecks.Str(c["slug"])).OfType<string>().ToList(),
                Titles = (f["choices"] as JsonArray ?? []).OfType<JsonObject>().Where(c => KindChecks.Str(c["slug"]) is not null)
                    .Select(c => (KindChecks.Str(c["slug"])!, KindChecks.Str((c["title"] as JsonObject)?["en"]) ?? "", KindChecks.Str((c["title"] as JsonObject)?["fa"]) ?? "")).ToList(),
                Target = KindChecks.Str(f["target"]),
            })
            .Where(f => PEMS.Application.Definitions.Slug.IsValid(f.Slug)).ToList();
        if (ModelAdoption.Parse(payload["adopt"]) is { } adopt) fields = fields.Where(f => adopt.IsOwn(f.Slug)).ToList();   // SCRUM-1418: the schema makes only the columns that are the model's own
        var indexes = (payload["indexes"] as JsonArray ?? []).OfType<JsonObject>()
            .Select(i => new ModelIndex((i["fields"] as JsonArray ?? []).Select(KindChecks.Str).OfType<string>().ToList(), i["unique"] is JsonValue u && u.TryGetValue<bool>(out var uq) && uq))
            .Where(i => i.Fields.Count > 0).ToList();
        return new ModelTable(module, slug, fields, indexes, version)
        {
            Legacy = ModelLegacy.Parse(payload["legacy"]), Adopted = payload["adopt"] is JsonObject, Changed = FieldChange.Of(payload), Payload = payload,
        };
    }

    /// <summary>The document the model was read from.</summary>
    public JsonObject? Payload { get; init; }

    /// <summary>SCRUM-1418: the fields whose type changed, and what becomes of their values.</summary>
    public IReadOnlyDictionary<string, FieldChange> Changed { get; init; } = new Dictionary<string, FieldChange>(StringComparer.Ordinal);

    /// <summary>SCRUM-1418: the adopted table (<see cref="ModelAdoptions.Resolve"/>), with the old columns of the changed fields as they were read before; null for a model with its own table.</summary>
    public AdoptedTable? Store { get; init; }

    /// <summary>SCRUM-1418: the table and key of the target of each lookup whose type changed, where that table exists.</summary>
    public IReadOnlyDictionary<string, (string Table, string Key)> Targets { get; init; } = new Dictionary<string, (string Table, string Key)>(StringComparer.Ordinal);

    /// <summary>The bracketed table whose columns the schema makes: the model's own, or the adopted one (the child of a table-per-type pair).</summary>
    public string Table => Store is { } store ? store.Parts?.Child ?? store.Table : ModelSql.Table(Module, Slug);

    /// <summary>The bracketed key column of <see cref="Table"/>.</summary>
    public string Key => Store?.Columns["id"] ?? "[id]";

    /// <summary>The name (no brackets) of the column of a field: its slug, in an adopted table <see cref="ModelSql.OwnColumn"/>.</summary>
    public string ColumnOf(string field) => Adopted ? ModelSql.OwnColumn(field) : field;

    /// <summary>SCRUM-1270: the record type table this model takes over once (a converted module, design §4), or null.</summary>
    public ModelLegacy? Legacy { get; init; }

    /// <summary>SCRUM-1302 (A7): the model adopts a table that is not its own; SCRUM-1418: <see cref="Fields"/> then holds only the fields with a column of their own in it.</summary>
    public bool Adopted { get; init; }
}
