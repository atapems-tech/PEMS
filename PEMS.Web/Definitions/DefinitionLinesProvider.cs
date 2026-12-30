using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Persistence.Services;

namespace PEMS.Web.Definitions;

/// <summary><c>definition-lines</c>: the columns of a list or the fields of a form of a model, as cards with the labels its users see.</summary>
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
        var key = views.ContainsKey(open) ? open : ModelUsersPage.Main(view.Current, views.Keys)!;
        if (show == "views")
            return views.Select(v => new JsonObject { ["key"] = v.Key, ["title"] = view.TextOf(v.Value["title"]) ?? view.TextOf(v.Value["create"]?["title"])
                ?? view.TextOf(v.Value["name"]) ?? v.Key, ["open"] = v.Key == key }).ToList();
        if (show == "page")
            return ModelSections.IsTable(views[key]) ? []
                : [new JsonObject { ["key"] = key, ["icon"] = "bi-box-arrow-up-right",
                ["title"] = view.Say(EngineText("definition.openPageUsers")), ["url"] = view.Address(url, ("view", key)) }];
        var lines = (JsonArray)views[key][property]!;
        var pointer = JsonPointer.Of([section, key, property]);
        var fields = Objects(view.Current["fields"]).Where(f => Str(f["slug"]) is not null).DistinctBy(f => Str(f["slug"])).ToDictionary(f => Str(f["slug"])!);
        return show == "rest" ? Rest(view, fields, lines, pointer, buttons)
            : lines.Select((line, at) => Line(view, fields, line, $"{pointer}/{at}", url, buttons,
                name => section == "form" ? null : new ModelFieldLines(view.Current).ColumnTitle(name, views[key]["rows"] as JsonObject))).ToList();
    }

    private static JsonObject Line(StudioView view, Dictionary<string, JsonObject> fields, JsonNode? line, string pointer, string? url, JsonNode? buttons,
        Func<string, JsonNode?> heads)
    {
        var name = DefinitionDesigner.NameOf(line) ?? "";
        var field = FieldOf(fields, line);
        var row = $"{view.Reference}|{JsonPointer.Parent(pointer)}|{JsonPointer.Segments(pointer)[^1]}";
        var actions = line is JsonObject { } o && Str(o["type"]) == "actions";
        return new JsonObject
        {
            ["key"] = row,
            ["title"] = view.TextOf((line as JsonObject)?["header"]) ?? view.TextOf((line as JsonObject)?["label"])
                ?? (actions ? view.Say(EngineText("definition.rowButtons")) : Standard(view, fields, line, pointer) ?? view.TextOf(field?["title"])
                ?? System(view, name) ?? view.TextOf(heads(name)) ?? name),
            ["muted"] = On((line as JsonObject)?["hidden"]), ["problem"] = view.ProblemAt(pointer),
            ["url"] = actions ? null : view.Address(url, ("pointer", pointer), ("row", row)), ["buttons"] = actions ? new JsonArray()
                : DefinitionCardsProvider.Buttons(view, buttons, ("field", name)),
        };
    }

    private static List<JsonObject> Rest(StudioView view, Dictionary<string, JsonObject> fields, JsonArray lines, string pointer, JsonNode? buttons)
    {
        var shown = lines.Select(l => FieldOf(fields, l)).OfType<JsonObject>().ToHashSet();
        return fields.Where(f => !shown.Contains(f.Value) && !On(f.Value["retired"])).Select(f => new JsonObject
        {
            ["key"] = f.Key, ["title"] = view.TextOf(f.Value["title"])
                ?? f.Key, ["buttons"] = DefinitionCardsProvider.Buttons(view, buttons, ("field", f.Key), ("lines", pointer)),
        }).ToList();
    }

    private static JsonObject? FieldOf(Dictionary<string, JsonObject> fields, JsonNode? line)
    {
        var name = Str((line as JsonObject)?[ModelFieldLines.Fills]) ?? DefinitionDesigner.NameOf(line) ?? "";
        if (fields.TryGetValue(name, out var same)) return same;
        var slug = Capital().Replace(name, "-$1").ToLowerInvariant();
        return new[] { "", "-name", "-id", "-id-name" }.Where(end => slug.EndsWith(end, StringComparison.Ordinal))
            .Select(end => fields.GetValueOrDefault(slug[..^end.Length])).FirstOrDefault(f => f is not null);
    }

    private static string? Standard(StudioView view, Dictionary<string, JsonObject> fields, JsonNode? line, string pointer)
        => JsonPointer.Segments(pointer)[0] == "form" && (line as JsonObject)?[ModelFieldLines.Fills] is null && DefinitionDesigner.NameOf(line) is { } name
            && !fields.ContainsKey(name)
            ? view.TextOf(StandardTexts.Of(name)) : null;

    private static string? System(StudioView view, string name) => ModelFieldLines.SystemColumns.TryGetValue(name, out var column)
        ? view.Say(column.En, column.Fa) : null;

    [GeneratedRegex("([A-Z])", RegexOptions.CultureInvariant)]
    private static partial Regex Capital();
}
