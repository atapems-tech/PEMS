using System.Text.Json.Nodes;
using PEMS.Web.Definitions;

namespace PEMS.Tests.TestSupport;

/// <summary>SCRUM-1420: the shipped settings models as they are read while nobody has saved them: the defaults of their fields.</summary>
public static class ShippedSettings
{
    /// <summary>The settings rows of these models, by key; the defaults of a model until somebody saves a row, as the engine reads them.</summary>
    public static Dictionary<string, IReadOnlyDictionary<string, object?>> Of(params IEnumerable<string?> models)
    {
        var rows = new Dictionary<string, IReadOnlyDictionary<string, object?>>(StringComparer.Ordinal);
        foreach (var key in models.OfType<string>().Where(m => ShippedDefinitions.Exists("model", m)).Distinct(StringComparer.Ordinal))
            if (ModelRecords.Parse(key.Split('.')[0], key.Split('.')[1], ShippedDefinitions.Payload("model", key)) is { } type
                && (type.Singleton ? RecordRules.Unsaved(type) : RecordRules.Filled(type, new Dictionary<string, object?>())) is { Count: > 0 } row) rows[key] = row;
        return rows;
    }

    /// <summary>The payload of a source or an action as it runs: its settings and named texts filled in.</summary>
    public static JsonObject Filled(JsonObject payload)
        => (JsonObject)ParameterSettings.WithTexts(ParameterSettings.Filled(ParameterSettings.WithOwnTexts(WithStages(payload), "en")!, (model, field) => Of(model).GetValueOrDefault(model)?.GetValueOrDefault(field)), TextsOf);

    /// <summary>SCRUM-1427: the payload with the stages it takes from other shipped sources.</summary>
    private static JsonObject WithStages(JsonObject payload)
    {
        if (ParameterSettings.SharedStages(payload["parameters"]).Count == 0) return payload;
        var filled = (JsonObject)payload.DeepClone();
        filled["parameters"] = ParameterSettings.WithStages(payload["parameters"]!, source => ParameterSettings.StagesOf(ShippedDefinitions.Payload("data-source", source))!);
        return filled;
    }

    /// <summary>SCRUM-1426: the titles of the choices or statuses of a shipped field (<c>module.model.field</c>, with <c>.stored</c> for the words of the table); null when it has none.</summary>
    public static JsonObject? TextsOf(string named)
    {
        var parts = named.Split('.');
        var key = $"{parts[0]}.{parts[1]}";
        if (!ShippedDefinitions.Exists("model", key)) return null;
        var type = ModelRecords.Parse(parts[0], parts[1], ShippedDefinitions.Payload("model", key));
        return type.Field(parts[2]) is not { } field ? null
            : ParameterSettings.TextsOf(type, field, field.Type == "status" && ShippedDefinitions.Exists("flow", type.FlowKey) ? ShippedDefinitions.Payload("flow", type.FlowKey).ToJsonString() : null, parts.Length > 3);
    }
}
