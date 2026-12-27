using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore.Metadata;
using PEMS.Application.Definitions;
using PEMS.Persistence.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>
/// the fixed access of a model (<see cref="FixedModels"/>). Its read roles decide every read and its write roles every write: a permission, all rows or open
/// counts that another definition names lift nothing (<see cref="RecordAccess.RowsForAsync"/>), and only a record action that passed the write roles writes it
/// (<see cref="RecordWrites.ReadOnly"/>).
/// </summary>
public static class FixedAccess
{
    private static readonly CatalogInputs Allowed = CatalogInputs.Of("model.fixed");

    /// <summary>The model with its fixed roles; a side that names none is closed to everybody.</summary>
    public static RecordType Apply(RecordType type, JsonObject root)
        => root[FixedModels.Property] is not { } node ? type
            : type with { Fixed = true, ReadRoles = EntityJson.Names((node as JsonObject)?["read"]),
                WriteRoles = EntityJson.Names((node as JsonObject)?["write"]),
                FixedLabels = EntityJson.Names((node as JsonObject)?["labels"]) };

    /// <summary>The definition check of the section itself.</summary>
    public static void Validate(JsonObject root, List<DefinitionFieldError> errors)
    {
        if (root[FixedModels.Property] is not { } node) return;
        const string at = "/" + FixedModels.Property;
        if (node is not JsonObject access || Allowed.Unknown(access).Any()
            || access.Any(p => EntityJson.Names(p.Value) is not { Count: > 0 } names || names.Contains("")) || access["read"] is null)
            errors.WrongType(at, "fixed is { read, write, labels, owns }: the roles that read, the roles that write (left out: nobody), the fields other "
                + "models may show as a label and further tables the model keeps.");
        else if ((root["adopt"] as JsonObject)?["table"] is null)
            errors.WrongType(at, "A model with fixed access adopts its table by name (storage.adopt.table).");
    }

    /// <summary>The tables of <paramref name="adopt"/> that a fixed model other than <paramref name="key"/> owns, as <c>table (model)</c>.</summary>
    public static IReadOnlyList<string> Foreign(string key, ModelAdoption adopt, EntityCatalog catalog, IModel? model, FixedModels package)
        => AdoptedSecrets.Tables(adopt, catalog, model).Select(t => (t.Table, Owner: package.OwnerOf(t.Schema, t.Table)))
            .Where(t => t.Owner is not null && t.Owner != key)
            .Select(t => $"{t.Table} ({t.Owner})").Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}

/// <summary>What a draft of a model is refused for: another content than the package for a fixed model, a <c>fixed</c> of its own, or a table a fixed model
/// owns.</summary>
public sealed class FixedModelCheck(EntityCatalog catalog, FixedModels package) : IDefinitionKeyedCheck
{
    public string Kind => FixedModels.Kind;

    public Task<IReadOnlyList<DefinitionFieldError>> CheckAsync(string appKey, string key, string payloadJson, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<DefinitionFieldError>>(Problem(key, payloadJson) is { } problem ? [problem] : []);

    private DefinitionFieldError? Problem(string key, string payloadJson)
    {
        JsonObject? root;
        try { root = JsonNode.Parse(payloadJson) as JsonObject; } catch (JsonException) { return null; }   // the kind's own check says it
        if (root is null) return null;
        if (package.PayloadOf(key) is { } shipped)
            return JsonNode.DeepEquals(root, JsonNode.Parse(shipped)) ? null : new("", "fixed-access", "Def_Err_Type",
                "The access of this model is fixed: "
                    + "it comes with the product and cannot be changed here.", "دسترسیِ این مدل ثابت است: همراه محصول می‌آید و اینجا تغییر نمی‌کند.");
        if (root[FixedModels.Property] is not null)
            return new("/" + FixedModels.Property, "not-allowed", "Def_Err_Type",
                "Only a model that comes with the product has a fixed access.", "فقط مدلی که همراه محصول می‌آید دسترسیِ ثابت دارد.");
        if (ModelAdoption.Parse(FieldChange.EarlierAdopt(root)) is not { } adopt
            || FixedAccess.Foreign(key, adopt, catalog, RecordWhere.Model, package) is not { Count: > 0 } foreign) return null;
        var names = string.Join(", ", foreign);
        return new("/adopt", "owned-table", "Def_Err_Type",
            $"These tables belong to a model with fixed access: {names}.", $"این جدول‌ها از آنِ مدلی با دسترسیِ ثابت‌اند: {names}.");
    }
}

/// <summary>A part of any other definition that names a fixed model names no right of its own beside it (run time would not follow it:
/// <see cref="RecordAccess.RowsForAsync"/>).</summary>
public sealed class FixedPartCheck(string kind, FixedModels package) : IDefinitionKeyedCheck
{
    /// <summary>The kinds whose parts read or write a model.</summary>
    public static readonly IReadOnlyList<string> Kinds = ["model", "workflow", "screen", "page", "form", "data-source", "action"];

    private static readonly string[] Lifts = [RecordAccess.Permission, "allRows", "everyRow", OpenCounts.Key];

    public string Kind => kind;

    public Task<IReadOnlyList<DefinitionFieldError>> CheckAsync(string appKey, string key, string payloadJson, CancellationToken ct = default)
    {
        var errors = new List<DefinitionFieldError>();
        // the kind's own check says it
        try { if (package.PayloadOf(key) is null || kind != FixedModels.Kind) Walk(JsonNode.Parse(payloadJson), "", errors); } catch (JsonException) { }
        return Task.FromResult<IReadOnlyList<DefinitionFieldError>>(errors);
    }

    private void Walk(JsonNode? node, string at, List<DefinitionFieldError> errors)
    {
        if (node is JsonArray list) for (var i = 0; i < list.Count; i++) Walk(list[i], $"{at}/{i}", errors);
        if (node is not JsonObject part) return;
        if (part.Select(p => Str(p.Value)).OfType<string>().FirstOrDefault(v => package.PayloadOf(v) is not null) is { } model)
            foreach (var name in Lifts.Where(part.ContainsKey))
                errors.Add(new($"{at}/{name}", "fixed-access", "Def_Err_Type",
                    $"The access of {model} is fixed: '{name}' cannot be given here.", $"دسترسیِ {model} ثابت است: «{name}» را نمی‌توان اینجا داد."));
        foreach (var (name, child) in part) Walk(child, $"{at}/{DefinitionSections.Escape(name)}", errors);
    }
}
