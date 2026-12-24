using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>
/// The choices of the select filters of a <c>page-filters</c> bar (batch 5): <c>bindings.filterOptions</c> is a list of <c>{ field, source, valueField, labelField, searched }</c>; every row of the /d/ source, read with the
/// rights of the user, becomes one of the <c>options</c> of the field with that name. A value that is not text is shown as it is. SCRUM-767: a source that is a list of options (the same one a form field names) gives its
/// options as they are, value and label in fa and en. SCRUM-1384: with <c>searched</c> such a list is not read; the field gets the address of its search (<see cref="OptionSearch"/>) and the value now on the page.
/// </summary>
public static partial class PageFilterChoices
{
    [GeneratedRegex("^/d/([a-z0-9][a-z0-9._-]*)$")]
    private static partial Regex Source();

    /// <summary>The key of the data source an address names (<c>/d/key</c>); null for any other text.</summary>
    internal static string? KeyOf(string? address) => Source().Match(address ?? "") is { Success: true } m ? m.Groups[1].Value : null;

    private static bool Searched(JsonObject binding) => KindChecks.IsTrue(binding["searched"]);

    /// <summary>The source of the searched filter <paramref name="field"/> anywhere in the regions of a page; null when there is none.</summary>
    public static string? SearchedSource(JsonNode? page, string field) => page switch
    {
        JsonObject part => ((part["bindings"] as JsonObject)?["filterOptions"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(b => Searched(b) && EntityJson.Str(b["field"]) == field) is { } binding
            ? KeyOf(EntityJson.Str(binding["source"])) : part.Select(p => SearchedSource(p.Value, field)).FirstOrDefault(found => found is not null),
        JsonArray parts => parts.Select(p => SearchedSource(p, field)).FirstOrDefault(found => found is not null),
        _ => null,
    };

    /// <summary>Puts the choices into the fields of <paramref name="options"/>; the text of the problem when they cannot be given. <paramref name="searches"/> false: a part of a component definition, which the address of a page does not reach, so its lists are read whole.</summary>
    public static async Task<string?> ApplyAsync(DataSourceExecutor? data, FormOptionsHydrator? lists, JsonArray bindings, JsonObject options, PipelineRequest request, bool searches, CancellationToken ct)
    {
        if (data is null) return "the filter choices cannot be read here.";
        if (options["fields"] is not JsonArray fields) return null;
        foreach (var binding in bindings.OfType<JsonObject>())
        {
            var (name, value) = (EntityJson.Str(binding["field"]), EntityJson.Str(binding["valueField"]));
            if (KeyOf(EntityJson.Str(binding["source"])) is not { } key || name is null || value is null) return "a filter choice binding needs a /d/ source, a field and a valueField.";
            var field = fields.OfType<JsonObject>().FirstOrDefault(f => EntityJson.Str(f["name"]) == name) ?? [];
            var asked = searches && Searched(binding) ? new OptionSearch(null, Values: EntityJson.Str(field["value"]) is { Length: > 0 } chosen ? [chosen] : []) : null;
            var (decided, list) = lists is null ? (OptionsAccess.NotOptions, []) : await lists.OptionsAsync(key, request, ct, asked);
            if (decided == OptionsAccess.Allowed)
            {
                field["options"] = JsonSerializer.SerializeToNode(list, PEMS.UI.Abstractions.PemsJson.Options);
                if (asked is not null) field["searchUrl"] = $"/p/{request.Key}/options/{name}";
                continue;
            }
            if (decided is not (OptionsAccess.NotOptions or OptionsAccess.Forbidden)) return $"the filter choices of \"{name}\" are not available ({decided}).";
            var (status, rows) = await GridRows.EveryAsync(data, key, request.Culture, request.Roles, request.UserName, request.AppKey, ct);
            if (status != DataStatus.Ok) return $"the filter choices of \"{name}\" are not available ({status}).";
            field["options"] = Choices(rows, value, EntityJson.Str(binding["labelField"]));
        }
        return null;
    }

    /// <summary>The rows as choices; without a <paramref name="labelField"/> the label is the "label" of a row that has it (the rows of an options operation), else the value.</summary>
    private static JsonArray Choices(List<object> rows, string valueField, string? labelField)
    {
        var choices = new JsonArray();
        foreach (var item in rows)
        {
            if (JsonSerializer.SerializeToNode(item) is not JsonObject row) continue;
            string Text(string name) => row[name] is JsonValue v ? (v.GetValueKind() == JsonValueKind.String ? (string?)v : v.ToJsonString().Trim('"')) ?? "" : "";
            var label = Text(labelField ?? (row.ContainsKey("label") ? "label" : valueField));
            choices.Add(new JsonObject { ["value"] = Text(valueField), ["label"] = new JsonObject { ["en"] = label, ["fa"] = label } });
        }
        return choices;
    }
}
