using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>The page or form a module screen holds is checked as every other page or form before it is published; it says
/// who may open it, and it shows at least one part.</summary>
public sealed class ScreenPartCheck(IEnumerable<IDefinitionPart> parts, DefinitionLimits limits) : IDefinitionKeyedCheck
{
    private const string Page = "page", Form = "form";

    public string Kind => SlugKinds.Screen;

    public Task<IReadOnlyList<DefinitionFieldError>> CheckAsync(string appKey, string key, string payloadJson, CancellationToken ct = default)
    {
        var errors = new List<DefinitionFieldError>();
        if (Slug.TryParseKey(Kind, key, out _, out var model, out _) && model is null && JsonNode.Parse(payloadJson) is JsonObject screen)
            foreach (var part in parts.Where(p => p.Key is Page or Form))
                if (screen[part.Key] is JsonObject held) errors.AddRange(Found(part, key, (JsonObject)held.DeepClone()));
        return Task.FromResult<IReadOnlyList<DefinitionFieldError>>(errors);
    }

    private IEnumerable<DefinitionFieldError> Found(IDefinitionPart part, string key, JsonObject held)
    {
        if (part.Key == Form) held["id"] ??= key;   // as it is served
        var found = part.Validate(held.ToJsonString(), limits).Select(e => e with { Pointer = "/" + part.Key + e.Pointer });
        var isEmpty = part.Key == Page && held["regions"] is JsonObject regions && held["template"] is null
            && regions.All(r => r.Value is JsonArray { Count: 0 });
        if (isEmpty) found = found.Append(ScreenFields.Empty("/" + Page + "/regions"));
        return !string.IsNullOrWhiteSpace(Str(held["permission"])) ? found
            : found.Append(DefinitionFieldError.Told($"/{part.Key}/permission", "required", "Def_Err_Required", EngineWords.InBoth("screen.needsPermission")));
    }
}
