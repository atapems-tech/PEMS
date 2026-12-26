using System.Text.Json.Nodes;
using PEMS.Web.Definitions;

namespace PEMS.Tests.TestSupport;

/// <summary>SCRUM-1420: the shipped settings models as they are read while nobody has saved them: the defaults of their fields.</summary>
public static class ShippedSettings
{
    /// <summary>The settings rows of these models, by key; a model that is no singleton with defaults has none.</summary>
    public static Dictionary<string, IReadOnlyDictionary<string, object?>> Of(params IEnumerable<string?> models)
    {
        var rows = new Dictionary<string, IReadOnlyDictionary<string, object?>>(StringComparer.Ordinal);
        foreach (var key in models.OfType<string>().Where(m => ShippedDefinitions.Exists("model", m)).Distinct(StringComparer.Ordinal))
            if (ModelRecords.Parse(key.Split('.')[0], key.Split('.')[1], ShippedDefinitions.Payload("model", key)) is { Singleton: true } type && RecordRules.Unsaved(type) is { } row) rows[key] = row;
        return rows;
    }

    /// <summary>The payload of a source or an action as it runs: its settings filled in.</summary>
    public static JsonObject Filled(JsonObject payload)
        => (JsonObject)ParameterSettings.Filled(payload, (model, field) => Of(model).GetValueOrDefault(model)?.GetValueOrDefault(field));
}
