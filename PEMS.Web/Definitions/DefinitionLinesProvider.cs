using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Persistence.Services;

namespace PEMS.Web.Definitions;

/// <summary>
/// <c>definition-lines</c>: the columns of a list or the fields of a form of a model, as cards with the labels its users see. Filters: <c>ref</c> (the stored
/// model, <c>...@stored</c>), <c>section</c> (<c>list</c> or <c>form</c>), <c>view</c> (which one of them; the first one when it is empty) and <c>show</c>:
/// <c>lines</c> (as they stand), <c>rest</c> (the fields of the model that are not shown), <c>views</c> (the lists or forms themselves, the tables of other
/// pages last) or <c>page</c> (the page on which the users see the chosen list; none for a table that stands in other pages). Parameters: <c>url</c> (template
/// with <c>{pointer}</c>, <c>{row}</c>, <c>{view}</c>) and <c>buttons</c> (their values also with <c>{lines}</c>, the pointer of the list, and <c>{field}</c>).
/// </summary>
public sealed partial class DefinitionLinesProvider(IServiceScopeFactory scopes) : StudioProvider(scopes, "definition-lines")
{
    protected override Task<IReadOnlyList<JsonObject>> RowsAsync(IServiceProvider services, StudioView view, GridDataRequest request, CancellationToken ct)
        => Task.FromResult(Rows(view, WorkbenchRows.FilterValue(request, "section"), WorkbenchRows.FilterValue(request, "view"),
            WorkbenchRows.FilterValue(request, "show"),
            request.Parameters.GetValueOrDefault("url"), Json(request, "buttons")));

    public static IReadOnlyList<JsonObject> Rows(StudioView view, string section, string open, string show, string? url, JsonNode? buttons)
    {
        var property = section == "form" ? "fields" : "columns";
        var views = (view.Current[section] as JsonObject ?? []).Where(v => v.Value is JsonObject o && o[property] is JsonArray)
            .OrderBy(v => ModelSections.IsTable(v.Value))
            .ToDictionary(v => v.Key, v => (JsonObject)v.Value!, StringComparer.Ordinal);
        if (views.Count == 0) return [];
        if (show == "views")
            return views.Select(v => new JsonObject { ["key"] = v.Key, ["title"] = view.TextOf(v.Value["title"]) ?? view.TextOf(v.Value["create"]?["title"])
                ?? view.TextOf(v.Value["name"]) ?? v.Key, ["url"] = view.Address(url, ("view", v.Key)) }).ToList();
        var key = views.ContainsKey(open) ? open : ModelUsersPage.Main(view.Current, views.Keys)!;
        if (show == "page")
            return ModelSections.IsTable(views[key]) ? []
                : [new JsonObject { ["key"] = key, ["icon"] = "bi-box-arrow-up-right",
                ["title"] = view.Say("Open the page of the users", "باز کردن صفحه کاربران"), ["url"] = view.Address(url, ("view", key)) }];
        var lines = (JsonArray)views[key][property]!;
        var pointer = JsonPointer.Of([section, key, property]);
        var fields = Objects(view.Current["fields"]).Where(f => Str(f["slug"]) is not null).DistinctBy(f => Str(f["slug"])).ToDictionary(f => Str(f["slug"])!);
        return show == "rest" ? Rest(view, fields, lines, pointer, buttons)
            : lines.Select((line, at) => Line(view, fields, line, $"{pointer}/{at}", url, buttons)).ToList();
    }

    private static JsonObject Line(StudioView view, Dictionary<string, JsonObject> fields, JsonNode? line, string pointer, string? url, JsonNode? buttons)
    {
        var name = DefinitionStudio.NameOf(line) ?? "";
        var field = FieldOf(fields, line);
        var row = $"{view.Reference}|{JsonPointer.Parent(pointer)}|{JsonPointer.Segments(pointer)[^1]}";
        var actions = line is JsonObject { } o && Str(o["type"]) == "actions";
        return new JsonObject
        {
            ["key"] = row,
            ["title"] = view.TextOf((line as JsonObject)?["header"]) ?? view.TextOf((line as JsonObject)?["label"])
                ?? (actions ? view.Say("Row buttons", "دکمه‌های ردیف") : Standard(view, fields, line, pointer) ?? view.TextOf(field?["title"])
                ?? System(view, name) ?? name),
            ["muted"] = DefinitionChecks.On((line as JsonObject)?["hidden"]), ["problem"] = view.ProblemAt(pointer),
            ["url"] = actions ? null : view.Address(url, ("pointer", pointer), ("row", row)), ["buttons"] = actions ? new JsonArray()
                : DefinitionCardsProvider.Buttons(view, buttons, ("field", name)),
        };
    }

    /// <summary>The fields of the model nobody sees here yet.</summary>
    private static List<JsonObject> Rest(StudioView view, Dictionary<string, JsonObject> fields, JsonArray lines, string pointer, JsonNode? buttons)
    {
        var shown = lines.Select(l => FieldOf(fields, l)).OfType<JsonObject>().ToHashSet();
        return fields.Where(f => !shown.Contains(f.Value) && !DefinitionChecks.On(f.Value["retired"])).Select(f => new JsonObject
        {
            ["key"] = f.Key, ["title"] = view.TextOf(f.Value["title"])
                ?? f.Key, ["buttons"] = DefinitionCardsProvider.Buttons(view, buttons, ("field", f.Key), ("lines", pointer)),
        }).ToList();
    }

    /// <summary>The field a line shows: the one it says it fills (<c>field</c>), by its slug, or by the name a list or form gives its value (<c>vendorId</c>
    /// and <c>vendorIdName</c> show <c>vendor</c>).</summary>
    private static JsonObject? FieldOf(Dictionary<string, JsonObject> fields, JsonNode? line)
    {
        var name = Str((line as JsonObject)?[ModelFieldLines.Fills]) ?? DefinitionStudio.NameOf(line) ?? "";
        if (fields.TryGetValue(name, out var same)) return same;
        var slug = Capital().Replace(name, "-$1").ToLowerInvariant();
        return new[] { "", "-name", "-id", "-id-name" }.Where(end => slug.EndsWith(end, StringComparison.Ordinal))
            .Select(end => fields.GetValueOrDefault(slug[..^end.Length])).FirstOrDefault(f => f is not null);
    }

    /// <summary>The text a line of a form has by its name when it names no field of the model.</summary>
    private static string? Standard(StudioView view, Dictionary<string, JsonObject> fields, JsonNode? line, string pointer)
        => JsonPointer.Segments(pointer)[0] == "form" && (line as JsonObject)?[ModelFieldLines.Fills] is null && DefinitionStudio.NameOf(line) is { } name
            && !fields.ContainsKey(name)
            ? view.TextOf(StandardTexts.Of(name)) : null;

    private static string? System(StudioView view, string name) => ModelFieldLines.SystemColumns.TryGetValue(name, out var column)
        ? view.Say(column.En, column.Fa) : null;

    [GeneratedRegex("([A-Z])", RegexOptions.CultureInvariant)]
    private static partial Regex Capital();
}
