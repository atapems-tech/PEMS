using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>SCRUM-1419: what an effect of a step does, as a sentence, with the names of the fields of the model. A kind without a sentence is named as it is written.</summary>
public sealed class EffectWords(JsonObject? model, string? culture)
{
    private readonly bool _fa = DefinitionChanges.IsPersian(culture);
    private readonly Dictionary<string, string> _fields = (model?["fields"] as JsonArray ?? []).OfType<JsonObject>().Where(f => Str(f["slug"]) is not null).DistinctBy(f => Str(f["slug"]))
        .ToDictionary(f => Str(f["slug"])!, f => DefinitionChanges.TitleOf(f, DefinitionChanges.IsPersian(culture)), StringComparer.Ordinal);

    public string Of(JsonObject effect)
    {
        var sentence = Str(effect["kind"]) switch
        {
            "set-field" => Say($"Sets {Field(effect)} to {Value(effect)}", $"{Field(effect)} را برابر {Value(effect)} می‌گذارد"),
            "create-record" => Say($"Makes a new record of {Str(effect["model"])}", $"یک رکورد تازه از {Str(effect["model"])} می‌سازد"),
            "update-records" => Say($"Changes the matching records of {Str(effect["model"])}", $"رکوردهای مربوط در {Str(effect["model"])} را تغییر می‌دهد"),
            "clone-record" => Say("Makes a copy of the record", "از رکورد یک رونوشت می‌سازد"),
            "notify" => Say($"Tells {Told(effect)}", $"به {Told(effect)} خبر می‌دهد"),
            "resolve-notifications" => Say("Closes the notices that are done", "اعلان‌های انجام‌شده را می‌بندد"),
            var kind => Say($"Runs {kind}", $"{kind} را اجرا می‌کند"),
        };
        return effect["when"] is null ? sentence + "." : sentence + Say(", only under its condition.", "، فقط اگر شرط آن برقرار باشد.");
    }

    private string Say(string en, string fa) => _fa ? fa : en;

    private string Field(JsonObject effect) => Str(effect["field"]) is { } slug ? Say("\"", "«") + _fields.GetValueOrDefault(slug, slug) + Say("\"", "»") : "";

    private string Value(JsonObject effect) => effect["value"] switch
    {
        null => Say("no value", "خالی"),
        var v when Str(v) == "now" => Say("the present time", "زمان کنونی"),
        var v when Str(v) == "user" => Say("the person who does the step", "انجام‌دهنده‌ی گام"),
        var v => Str(v) ?? v.ToJsonString(),
    };

    private string Told(JsonObject effect)
        => effect["roles"] is JsonArray { Count: > 0 } roles ? string.Join(Say(", ", "، "), roles.Select(Str).OfType<string>()) : Say("the people it names", "کسانی که نام برده است");

    private static string? Str(JsonNode? node) => ModelFieldLines.Str(node);
}
