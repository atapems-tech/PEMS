using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>What an effect of a step does, as a sentence, with the names of the fields of the model. A kind without a sentence is named as it is
/// written.</summary>
public sealed class EffectWords(JsonObject? model, string? culture)
{
    private readonly bool _fa = DefinitionChanges.IsPersian(culture);
    private readonly Dictionary<string, string> _fields = (model?["fields"] as JsonArray ?? []).OfType<JsonObject>().Where(f => Word(f["slug"]) is not null)
        .DistinctBy(f => Word(f["slug"]))
        .ToDictionary(f => Word(f["slug"])!, f => DefinitionChanges.TitleOf(f, DefinitionChanges.IsPersian(culture)), StringComparer.Ordinal);

    public string Of(JsonObject effect)
    {
        var model = Word(effect["model"]);
        var sentence = Word(effect["kind"]) switch
        {
            "set-field" => Say(_fa, "effect.set-field", Field(effect), Value(effect)),
            "notify" => Say(_fa, "effect.notify", Told(effect)),
            var kind and ("create-record" or "update-records" or "clone-record" or "resolve-notifications") => Say(_fa, "effect." + kind, model),
            var kind => Say(_fa, "effect.other", kind),
        };
        return effect["when"] is null ? sentence + "." : Say(_fa, "effect.conditional", sentence);
    }

    private string Field(JsonObject effect)
        => Word(effect["field"]) is { } slug ? Say(_fa, "definitionChange.quoted", _fields.GetValueOrDefault(slug, slug)) : "";

    private string Value(JsonObject effect) => effect["value"] switch
    {
        null => Say(_fa, "effect.noValue"),
        var v when Word(v) is "now" or "user" => Say(_fa, "effect.value." + Word(v)),
        var v => Word(v) ?? v.ToJsonString(),
    };

    private string Told(JsonObject effect)
        => effect["roles"] is JsonArray { Count: > 0 } roles ? string.Join(Say(_fa, "list.comma"), roles.Select(Word).OfType<string>())
            : Say(_fa, "effect.namedPeople");
}
