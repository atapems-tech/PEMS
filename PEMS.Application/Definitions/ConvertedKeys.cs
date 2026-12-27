using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>
/// an old key keeps answering after its definition was converted: a record type converted to a model is the published model whose <c>legacy.recordType</c> is
/// the old key . Read through the store (its cached list of the kind), so a publish is seen as soon as the store sees it. The old key itself always wins: this
/// is asked only when the old kind has no published definition of that key.
/// </summary>
public static class ConvertedKeys
{
    /// <summary>The published model converted from the record type <paramref name="oldKey"/>, or null.</summary>
    public static async Task<PublishedDefinition?> ModelOfRecordTypeAsync(IDefinitionStore store, string? oldKey, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(oldKey)) return null;
        var needle = "\"" + oldKey + "\"";
        foreach (var definition in await store.ListPublishedAsync(SlugKinds.Model, "core", ct))
        {
            // a cheap look first: the payload names the old key somewhere, or it cannot be the one
            if (definition.Key == oldKey || !definition.PayloadJson.Contains(needle, StringComparison.Ordinal)) continue;
            if (RecordTypeOf(definition.PayloadJson) == oldKey) return definition;
        }
        return null;
    }

    /// <summary>
    /// the option source that took the place of the choice list <paramref name="oldKey"/>, so a customised form or page that still names it finds the same
    /// choices: <c>m.x.options</c> for the list <c>{recordType}-options</c> of a converted record type, <c>m.x.f.options</c> for the list a field with choices
    /// names as its <c>formerOptions</c>; null when no model took it over.
    /// </summary>
    public static async Task<string?> OptionsNowAsync(IDefinitionStore store, string oldKey, CancellationToken ct = default)
    {
        if (await ModelOfRecordTypeAsync(store, DerivedDataSources.RecordTypeOf(DerivedDataSources.Kind, oldKey), ct) is { } model)
            return model.Key + ".options";
        var needle = "\"" + oldKey + "\"";
        foreach (var definition in await store.ListPublishedAsync(SlugKinds.Model, "core", ct))
            if (definition.PayloadJson.Contains("\"" + FormerOptions + "\"", StringComparison.Ordinal)
                && definition.PayloadJson.Contains(needle, StringComparison.Ordinal)
                && JsonNode.Parse(definition.PayloadJson)?["fields"] is JsonArray fields
                && fields.OfType<JsonObject>().FirstOrDefault(f => (string?)f[FormerOptions] == oldKey) is { } field)
                return $"{definition.Key}.{(string?)field["slug"]}.options";
        return null;
    }

    /// <summary>The old key of the options <paramref name="key"/> of a model or of one of its fields, the reverse of <see cref="OptionsNowAsync"/>; null when
    /// they had none. The grants stored for it still count.</summary>
    public static async Task<string?> OptionsBeforeAsync(IDefinitionStore store, string key, CancellationToken ct = default)
    {
        const string suffix = ".options";
        if (!key.EndsWith(suffix, StringComparison.Ordinal) || key[..^suffix.Length].Split('.') is not { Length: 2 or 3 } parts) return null;
        if (await store.GetPublishedAsync(SlugKinds.Model, parts[0] + "." + parts[1], "core", ct) is not { } model) return null;
        if (parts.Length == 2) return RecordTypeOf(model.PayloadJson) is { } type ? type + DerivedDataSources.OptionsSuffix : null;
        if (!model.PayloadJson.Contains("\"" + FormerOptions + "\"", StringComparison.Ordinal)) return null;
        var fields = JsonNode.Parse(model.PayloadJson)?["fields"] as JsonArray ?? [];
        return (string?)fields.OfType<JsonObject>().FirstOrDefault(f => (string?)f["slug"] == parts[2])?[FormerOptions];
    }

    /// <summary>The input of a field that names the choice list its choices replaced.</summary>
    public const string FormerOptions = "formerOptions";

    /// <summary>The record type a model payload says it was converted from (<c>legacy.recordType</c>); null when it names none.</summary>
    public static string? RecordTypeOf(string payloadJson)
    {
        if (!payloadJson.Contains("\"legacy\"", StringComparison.Ordinal)) return null;
        try { return JsonNode.Parse(payloadJson) is JsonObject o && o["legacy"] is JsonObject legacy && legacy["recordType"] is JsonValue v
            && v.TryGetValue<string>(out var named) ? named : null; }
        catch (System.Text.Json.JsonException) { return null; }
    }
}
