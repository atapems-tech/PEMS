using System.Text.Json.Serialization;

namespace PEMS.UI.Components;

// The columns of an item-rows field as pems-item-rows.js reads them; the parameter names are the names in the JSON.

internal sealed record ItemColumnJson(string key, string label, string kind, string? source, string? valueField, string? labelField,
    IReadOnlyDictionary<string, string>? fill,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IEnumerable<ItemOptionJson>? options);

/// <summary>SCRUM-1419: one choice of a select column.</summary>
internal sealed record ItemOptionJson(string value, string label);
