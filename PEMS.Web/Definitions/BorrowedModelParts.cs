using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>What a model takes from another model by naming it, so that it stands in one place.</summary>
public static partial class BorrowedModelParts
{
    /// <summary>The model whose access a flat model payload takes (section property <c>access.of</c>).</summary>
    public const string AccessOf = "accessOf";

    /// <summary>In place of the choices of a text field: the words its rows hold today (<see cref="ModelDefaults.UsedOptions"/>).</summary>
    public const string Used = "used";

    private const string Choices = "choices", RowAccess = "rowAccess", Fields = "fields";

    public static readonly IReadOnlyList<string> Access = [RowAccess, "rights", "everyone", "derivedOff", "derived", "permissions", "gates", "conditions"];

    [GeneratedRegex("\"(accessOf\"|choices\"\\s*:\\s*\")", RegexOptions.CultureInvariant)]
    private static partial Regex Borrows();

    public static bool In(string payloadJson) => Borrows().IsMatch(payloadJson);

    public static IReadOnlyList<string> ModelsOf(JsonObject payload)
        => FieldsOf(payload).Select(f => ModelOf(Named(f))).Append(Str(payload[AccessOf])).OfType<string>().Distinct(StringComparer.Ordinal).ToList();

    /// <summary>A copy of the payload with the parts it takes written out; <paramref name="models"/> gives the payloads of <see cref="ModelsOf"/>.
    /// Pure.</summary>
    public static JsonObject Whole(JsonObject payload, Func<string, JsonObject?> models)
    {
        var whole = payload.DeepClone().AsObject();
        foreach (var field in FieldsOf(whole))
            if (Named(field) is { } named && ChoicesOf(ModelOf(named) is { } model ? models(model) : null, named) is { } choices)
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
                EngineBoth("borrowed.accessKeyAnotherModelModule"));
        var fields = FieldsOf(payload).ToList();
        for (var i = 0; i < fields.Count; i++)
            if (Named(fields[i]) is { } named && ChoicesOf(ModelOf(named) is { } model && Near(model) ? models(model) : null, named) is null)
                yield return new($"/{Fields}/{i}/{Choices}", "unknown-field", "Def_Err_Type",
                    EngineBoth("borrowed.notFieldModuleChoicesIts", named));
    }

    /// <summary>The <paramref name="model"/> others take choices from: a status field has the statuses of its <paramref name="flow"/> as choices, each with the
    /// word the table keeps; a second status with the same word is left out. Pure.</summary>
    public static JsonObject? WithStatuses(JsonObject? model, JsonObject? flow)
    {
        if (model is null || flow is null || !HasStatus(model)) return model;
        var given = model.DeepClone().AsObject();
        foreach (var field in FieldsOf(given).Where(f => IsStatus(f) && f[Choices] is null))
        {
            var words = given["adopt"]?["columns"] is JsonObject columns ? (columns[Str(field["slug"]) ?? ""] as JsonObject)?["values"] : null;
            field[Choices] = new JsonArray(Objects(flow["statuses"]).Where(s => Str(s["slug"]) is not null)
                .Select(s => (Slug: Str(s["slug"])!, Word: Str(words?[Str(s["slug"])!]) ?? Str(s["slug"])!, Title: s["title"]))
                .DistinctBy(s => s.Word, StringComparer.Ordinal)
                .Select(s => (JsonNode)new JsonObject { ["slug"] = s.Slug, ["value"] = s.Word, ["title"] = s.Title?.DeepClone() }).ToArray());
        }
        return given;
    }

    public static bool HasStatus(JsonObject? model) => model is not null && FieldsOf(model).Any(IsStatus);

    private static bool IsStatus(JsonObject field) => Str(field["type"]) == "status";

    private static string? Named(JsonObject field) => Str(field[Choices]) is { } named && named != Used ? named : null;

    private static IEnumerable<JsonObject> FieldsOf(JsonObject payload) => Objects(payload[Fields]);

    private static string? ModelOf(string? field) => field?.LastIndexOf('.') is > 0 and var end ? field[..end] : null;

    private static JsonArray? ChoicesOf(JsonObject? model, string named)
        => model is null ? null : FieldsOf(model).FirstOrDefault(f => Str(f["slug"]) == named[(named.LastIndexOf('.') + 1)..])?[Choices] as JsonArray;
}

/// <summary>The read side in which every model has the parts it takes from other models (<see cref="BorrowedModelParts"/>).</summary>
public sealed class BorrowedPartsStore(IDefinitionStore inner) : IDefinitionStore
{
    public ModuleSwitch? Switch => inner.Switch;

    public async Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
    {
        var stored = await inner.GetPublishedAsync(kind, key, appKey, ct);
        return stored is null || kind != SlugKinds.Model || !BorrowedModelParts.In(stored.PayloadJson) ? stored
            : await WholeAsync(stored, (part, other) => inner.GetPublishedAsync(part, other, appKey, ct));
    }

    public async Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
    {
        var stored = await inner.ListPublishedAsync(kind, appKey, ct);
        if (kind != SlugKinds.Model || !stored.Any(d => BorrowedModelParts.In(d.PayloadJson))) return stored;
        var byKey = stored.ToDictionary(d => d.Key, StringComparer.Ordinal);
        var whole = new List<PublishedDefinition>(stored.Count);
        foreach (var d in stored)
            whole.Add(BorrowedModelParts.In(d.PayloadJson) ? await WholeAsync(d, (part, other) => part == kind
                ? Task.FromResult(byKey.GetValueOrDefault(other)) : inner.GetPublishedAsync(part, other, appKey, ct)) : d);
        return whole;
    }

    /// <summary>The definition with its taken parts; its hash changes with those of the models and flows it takes them from, so nothing that is kept by hash
    /// grows old.</summary>
    private static async Task<PublishedDefinition> WholeAsync(PublishedDefinition stored, Func<string, string, Task<PublishedDefinition?>> read)
    {
        if (JsonNode.Parse(stored.PayloadJson) is not JsonObject payload) return stored;
        var (models, hash) = (new Dictionary<string, JsonObject?>(StringComparer.Ordinal), stored.ContentHash);
        foreach (var key in BorrowedModelParts.ModelsOf(payload))
        {
            var other = key == stored.Key ? stored : await read(SlugKinds.Model, key);
            var model = other is null ? null : JsonNode.Parse(other.PayloadJson) as JsonObject;
            var flow = BorrowedModelParts.HasStatus(model) ? await read(SlugKinds.Flow, key) : null;
            models[key] = BorrowedModelParts.WithStatuses(model, flow is null ? null : JsonNode.Parse(flow.PayloadJson) as JsonObject);
            hash += ":" + other?.ContentHash + flow?.ContentHash;
        }
        return stored with { PayloadJson = BorrowedModelParts.Whole(payload, models.GetValueOrDefault).ToJsonString(PemsJson.Options), ContentHash = hash,
            StoredJson = stored.PayloadJson };
    }
}

/// <summary>The check of a model that takes parts from another, and of a model others take parts from: each of them is checked as it will be read, so a rule
/// that names a field the model does not have is refused before it is published.</summary>
public sealed class BorrowedPartsCheck(IDefinitionStore store) : IDefinitionKeyedCheck
{
    public string Kind => SlugKinds.Model;

    public async Task<IReadOnlyList<DefinitionFieldError>> CheckAsync(string appKey, string key, string payloadJson, CancellationToken ct = default)
    {
        if (JsonNode.Parse(payloadJson) is not JsonObject draft) return [];
        var (published, flows) = (await PayloadsAsync(Kind, appKey, ct), await PayloadsAsync(SlugKinds.Flow, appKey, ct));
        published[key] = draft;
        JsonObject? Given(string model) => BorrowedModelParts.WithStatuses(published.GetValueOrDefault(model), flows.GetValueOrDefault(model));
        var errors = BorrowedModelParts.Problems(key, draft, Given).ToList();
        if (errors.Count > 0) return errors;
        if (BorrowedModelParts.ModelsOf(draft).Count > 0) errors.AddRange(Checked(draft, Given));
        foreach (var (other, payload) in published.Where(p => p.Key != key && BorrowedModelParts.ModelsOf(p.Value).Contains(key)))
            errors.AddRange(BorrowedModelParts.Problems(other, payload, Given).Concat(Checked(payload, Given))
                .Select(e => new DefinitionFieldError("", e.Code, "Def_Err_Type",
                    EngineBoth("borrowed.takesPartModel", other, e.Message))));
        return errors;
    }

    private IEnumerable<DefinitionFieldError> Checked(JsonObject payload, Func<string, JsonObject?> models)
        => new ModelDefinitionKind()
            .Validate(BorrowedModelParts.Whole(payload, models).ToJsonString(PemsJson.Options), new DefinitionLimits());

    private async Task<Dictionary<string, JsonObject>> PayloadsAsync(string kind, string appKey, CancellationToken ct)
        => (await store.ListPublishedAsync(kind, appKey, ct)).Select(d => (d.Key, Payload: JsonNode.Parse(d.StoredJson ?? d.PayloadJson) as JsonObject))
            .Where(d => d.Payload is not null)
            .ToDictionary(d => d.Key, d => d.Payload!, StringComparer.Ordinal);
}
