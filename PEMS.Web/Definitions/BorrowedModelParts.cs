using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>
/// What a model takes from another model by naming it, so that it stands in one place:
/// <list type="bullet">
/// <item><c>"access": { "of": "shop.order" }</c>: the rows, rights, gates and conditions of that model; what the model says itself comes before it. The
/// permissions stay its own, unless that model names them;</item>
/// <item><c>"choices": "shop.order.priority"</c>: the choices of that field, of this or another model.</item>
/// </list>
/// The other model is one of the same module and says its access or choices itself. Access of a model that is not there is no access.
/// tools/unify/borrowed_parts.py holds the same rules.
/// </summary>
public static partial class BorrowedModelParts
{
    /// <summary>The model whose access a flat model payload takes (section property <c>access.of</c>).</summary>
    public const string AccessOf = "accessOf";

    private const string Choices = "choices", RowAccess = "rowAccess", Fields = "fields";

    /// <summary>The parts of the access that are taken. The fixed access, the grants and the phases name fields of one model and stay with it.</summary>
    public static readonly IReadOnlyList<string> Access = [RowAccess, "rights", "everyone", "derivedOff", "derived", "permissions", "gates", "conditions"];

    [GeneratedRegex("\"(accessOf\"|choices\"\\s*:\\s*\")", RegexOptions.CultureInvariant)]
    private static partial Regex Borrows();

    /// <summary>Whether the payload names another model for one of its parts.</summary>
    public static bool In(string payloadJson) => Borrows().IsMatch(payloadJson);

    /// <summary>The models the payload takes a part from.</summary>
    public static IReadOnlyList<string> ModelsOf(JsonObject payload)
        => FieldsOf(payload).Select(f => ModelOf(Str(f[Choices]))).Append(Str(payload[AccessOf])).OfType<string>().Distinct(StringComparer.Ordinal).ToList();

    /// <summary>A copy of the payload with the parts it takes written out; <paramref name="models"/> gives the payloads of <see cref="ModelsOf"/>.
    /// Pure.</summary>
    public static JsonObject Whole(JsonObject payload, Func<string, JsonObject?> models)
    {
        var whole = payload.DeepClone().AsObject();
        foreach (var field in FieldsOf(whole))
            if (Str(field[Choices]) is { } named && ChoicesOf(ModelOf(named) is { } model ? models(model) : null, named) is { } choices)
                field[Choices] = choices.DeepClone();
        if (Str(whole[AccessOf]) is not { } owner) return whole;
        whole.Remove(AccessOf);
        var given = models(owner) is { } other && other[AccessOf] is null ? other : null;
        var saysDerived = whole.ContainsKey("derived") || whole.ContainsKey("derivedOff");   // two ways to say one thing
        foreach (var part in Access)
            if (given is null) whole.Remove(part);
            else if (given[part] is { } value && !whole.ContainsKey(part) && !(saysDerived && part.StartsWith("derived", StringComparison.Ordinal)))
                whole[part] = value.DeepClone();
        if (given is null) whole[RowAccess] = new JsonObject { ["default"] = "none", ["rules"] = new JsonArray() };
        return whole;
    }

    /// <summary>What is wrong with the names in the payload itself: their shape, and what they point to.</summary>
    public static IEnumerable<DefinitionFieldError> Problems(string own, JsonObject payload, Func<string, JsonObject?> models)
    {
        bool Near(string? model) => model?.Split('.')[0] == own.Split('.')[0];
        if (payload[AccessOf] is { } owner
            && (Str(owner) is not { } key || key == own || !Near(key) || models(key) is not { } other || other[AccessOf] is not null))
            yield return new("/" + AccessOf, "unknown-model", "Def_Err_Type",
                Both("access.of is the key of "
                    + "another model of the module that says its access itself.", "access.of کلید مدل دیگری از همین ماژول است که دسترسی‌اش را خودش می‌گوید."));
        var fields = FieldsOf(payload).ToList();
        for (var i = 0; i < fields.Count; i++)
            if (Str(fields[i][Choices]) is { } named && ChoicesOf(ModelOf(named) is { } model && Near(model) ? models(model) : null, named) is null)
                yield return new($"/{Fields}/{i}/{Choices}", "unknown-field", "Def_Err_Type",
                    Both($"'{named}' is not a field of the module "
                        + "with choices of its own (module.model.field).", $"«{named}» فیلدی از همین ماژول با گزینه‌های خودش نیست (module.model.field)."));
    }

    private static IEnumerable<JsonObject> FieldsOf(JsonObject payload) => Objects(payload[Fields]);

    private static string? ModelOf(string? field) => field?.LastIndexOf('.') is > 0 and var end ? field[..end] : null;

    private static JsonArray? ChoicesOf(JsonObject? model, string named)
        => model is null ? null : FieldsOf(model).FirstOrDefault(f => Str(f["slug"]) == named[(named.LastIndexOf('.') + 1)..])?[Choices] as JsonArray;
}

/// <summary>The read side in which every model has the parts it takes from other models (<see cref="BorrowedModelParts"/>).</summary>
public sealed class BorrowedPartsStore(IDefinitionStore inner) : IDefinitionStore
{
    public async Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
    {
        var stored = await inner.GetPublishedAsync(kind, key, appKey, ct);
        return stored is null || kind != SlugKinds.Model || !BorrowedModelParts.In(stored.PayloadJson) ? stored
            : await WholeAsync(stored, other => inner.GetPublishedAsync(kind, other, appKey, ct));
    }

    public async Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
    {
        var stored = await inner.ListPublishedAsync(kind, appKey, ct);
        if (kind != SlugKinds.Model || !stored.Any(d => BorrowedModelParts.In(d.PayloadJson))) return stored;
        var byKey = stored.ToDictionary(d => d.Key, StringComparer.Ordinal);
        var whole = new List<PublishedDefinition>(stored.Count);
        foreach (var d in stored)
            whole.Add(BorrowedModelParts.In(d.PayloadJson) ? await WholeAsync(d, other => Task.FromResult(byKey.GetValueOrDefault(other))) : d);
        return whole;
    }

    /// <summary>The definition with its taken parts; its hash changes with those of the models it takes them from, so nothing that is kept by hash grows
    /// old.</summary>
    private static async Task<PublishedDefinition> WholeAsync(PublishedDefinition stored, Func<string, Task<PublishedDefinition?>> read)
    {
        if (JsonNode.Parse(stored.PayloadJson) is not JsonObject payload) return stored;
        var (models, hash) = (new Dictionary<string, JsonObject?>(StringComparer.Ordinal), stored.ContentHash);
        foreach (var key in BorrowedModelParts.ModelsOf(payload))
        {
            var other = key == stored.Key ? stored : await read(key);
            models[key] = other is null ? null : JsonNode.Parse(other.PayloadJson) as JsonObject;
            hash += ":" + other?.ContentHash;
        }
        return stored with { PayloadJson = BorrowedModelParts.Whole(payload, models.GetValueOrDefault).ToJsonString(PemsJson.Options), ContentHash = hash,
            StoredJson = stored.PayloadJson };
    }
}

/// <summary>
/// The check of a model that takes parts from another, and of a model others take parts from: each of them is checked as it will be read, so a rule that names
/// a field the model does not have is refused before it is published.
/// </summary>
public sealed class BorrowedPartsCheck(IDefinitionStore store, EntityCatalog catalog) : IDefinitionKeyedCheck
{
    public string Kind => SlugKinds.Model;

    public async Task<IReadOnlyList<DefinitionFieldError>> CheckAsync(string appKey, string key, string payloadJson, CancellationToken ct = default)
    {
        if (JsonNode.Parse(payloadJson) is not JsonObject draft) return [];
        var published = await PayloadsAsync(appKey, ct);
        published[key] = draft;
        var errors = BorrowedModelParts.Problems(key, draft, published.GetValueOrDefault).ToList();
        if (errors.Count > 0) return errors;
        if (BorrowedModelParts.ModelsOf(draft).Count > 0) errors.AddRange(Checked(draft, published));
        foreach (var (other, payload) in published.Where(p => p.Key != key && BorrowedModelParts.ModelsOf(p.Value).Contains(key)))
            errors.AddRange(BorrowedModelParts.Problems(other, payload, published.GetValueOrDefault).Concat(Checked(payload, published))
                .Select(e => new DefinitionFieldError("", e.Code, "Def_Err_Type",
                    Both($"{other} takes a part of this model: {e.Message}", $"{other} بخشی از این مدل را می‌گیرد: {e.Message}"))));
        return errors;
    }

    private IEnumerable<DefinitionFieldError> Checked(JsonObject payload, Dictionary<string, JsonObject> models)
        => new ModelDefinitionKind(catalog)
            .Validate(BorrowedModelParts.Whole(payload, models.GetValueOrDefault).ToJsonString(PemsJson.Options), new DefinitionLimits());

    private async Task<Dictionary<string, JsonObject>> PayloadsAsync(string appKey, CancellationToken ct)
        => (await store.ListPublishedAsync(Kind, appKey, ct)).Select(d => (d.Key, Payload: JsonNode.Parse(d.StoredJson ?? d.PayloadJson) as JsonObject))
            .Where(d => d.Payload is not null)
            .ToDictionary(d => d.Key, d => d.Payload!, StringComparer.Ordinal);
}
