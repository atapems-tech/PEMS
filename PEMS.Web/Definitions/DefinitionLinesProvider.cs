using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Persistence.Services;

namespace PEMS.Web.Definitions;

/// <summary><c>definition-lines</c>: the columns of a list, or of a table among the parts of a page, or the fields of a form of a model, as cards with the
/// labels its users see. A list is named by its key, a table by the place of its columns.</summary>
public sealed partial class DefinitionLinesProvider(IServiceScopeFactory scopes) : StudioProvider(scopes, "definition-lines")
{
    protected override Task<IReadOnlyList<JsonObject>> RowsAsync(IServiceProvider services, StudioView view, GridDataRequest request, CancellationToken ct)
        => Task.FromResult(Rows(view, WorkbenchRows.FilterValue(request, "section"), WorkbenchRows.FilterValue(request, "view"),
            WorkbenchRows.FilterValue(request, "show"),
            request.Parameters.GetValueOrDefault("url"), Json(request, "buttons")));

    public static IReadOnlyList<JsonObject> Rows(StudioView view, string section, string open, string show, string? url, JsonNode? buttons)
    {
        var views = Views(view, section);
        if (views.Count == 0) return [];
        var key = views.ContainsKey(open) ? open : ModelUsersPage.Main(view.Current, views.Keys)!;
        var (_, pointer, lines, rows, table) = views[key];
        if (show == "views")
            return views.Select(v => new JsonObject { ["key"] = v.Key, ["title"] = v.Value.Title, ["open"] = v.Key == key }).ToList();
        if (show == "page")
            return table is not null || ModelSections.IsTable(JsonPointer.Resolve(view.Current, JsonPointer.Parent(pointer))) ? []
                : [new JsonObject { ["key"] = key, ["icon"] = "bi-box-arrow-up-right",
                ["title"] = view.Say(EngineText("definition.openPageUsers")), ["url"] = view.Address(url, ("view", key)) }];
        var fields = Objects(view.Current["fields"]).Where(f => Str(f["slug"]) is not null).DistinctBy(f => Str(f["slug"])).ToDictionary(f => Str(f["slug"])!);
        if (show != "rest")
            return lines.Select((line, at) => Line(view, fields, line, $"{pointer}/{at}", url, buttons,
                name => section == "form" ? null : new ModelFieldLines(view.Current).ColumnTitle(name, rows))).ToList();
        // the rows of another source say themselves what they give
        if (table?.ShowsRecordsOf(DefinitionDesigner.KeyIn(view.Reference)) == false)
            return [new JsonObject { ["key"] = key, ["icon"] = "bi-info-circle", ["muted"] = true, ["title"] = view.Say(EngineText("definition.rowsOfOther")) }];
        // where several steps of a form could save the field, its card opens the question which one does
        var asks = DefinitionDesigner.SavesOf(view.Current, view.Reference, pointer)?.Choices.Count > 0;
        return Rest(view, fields, lines, pointer, asks ? null : buttons, asks ? url : null, key);
    }

    /// <summary>A list, a table or a form: what it is called, where its lines stand, and the source of its rows.</summary>
    private sealed record Shown(string Title, string Pointer, JsonArray Lines, JsonObject? Rows, PartTable? Table = null);

    // a list or a form without lines is still to be filled, unless it says one of these: then its lines come from there, or from the whole model
    private static readonly string[] Elsewhere = ["parts", "regions", "record", "template", "args", "step", "use", "with", "payload", "modes", "afterSave"];

    private static Dictionary<string, Shown> Views(StudioView view, string section)
    {
        var property = section == "form" ? "fields" : "columns";
        var views = (view.Current[section] as JsonObject ?? []).Where(v => v.Value is JsonObject o && (o[property] is JsonArray || !Elsewhere.Any(o.ContainsKey)))
            .OrderBy(v => ModelSections.IsTable(v.Value))
            .ToDictionary(v => v.Key, v => new Shown(TitleOf(view, v.Value!, v.Key), JsonPointer.Of([section, v.Key, property]), v.Value![property] as JsonArray ?? [],
                v.Value["rows"] as JsonObject), StringComparer.Ordinal);
        if (section != "list") return views;
        foreach (var table in PartTable.Of(view.Current))
        {
            var name = view.TextOf(table.Title) ?? Str(table.Part["id"]);
            views[table.Pointer] = new(string.Join(": ", new[] { TitleOf(view, table.Page, JsonPointer.Segments(table.Pointer)[1]), name }.OfType<string>()),
                table.Pointer, table.Columns, table.Rows, table);
        }
        return views;
    }

    private static string TitleOf(StudioView view, JsonNode entry, string key)
        => view.TextOf(entry["title"]) ?? view.TextOf(entry["create"]?["title"]) ?? view.TextOf(entry["name"]) ?? key;

    private static JsonObject Line(StudioView view, Dictionary<string, JsonObject> fields, JsonNode? line, string pointer, string? url, JsonNode? buttons,
        Func<string, JsonNode?> heads)
    {
        var name = DefinitionDesigner.NameOf(line) ?? "";
        var field = FieldOf(fields, line);
        var row = $"{view.Reference}|{JsonPointer.Parent(pointer)}|{JsonPointer.Segments(pointer)[^1]}";
        var actions = DefinitionDesigner.IsButtons(line);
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

    private static List<JsonObject> Rest(StudioView view, Dictionary<string, JsonObject> fields, JsonArray lines, string pointer, JsonNode? buttons,
        string? url, string form)
    {
        var shown = lines.Select(l => FieldOf(fields, l)).OfType<JsonObject>().ToHashSet();
        return fields.Where(f => !shown.Contains(f.Value) && !On(f.Value["retired"])).Select(f => new JsonObject
        {
            ["key"] = f.Key, ["title"] = view.TextOf(f.Value["title"])
                ?? f.Key, ["url"] = view.Address(url, ("form", form), ("field", f.Key), ("lines", pointer)), ["buttons"] = DefinitionCardsProvider.Buttons(view, buttons, ("field", f.Key), ("lines", pointer)),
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
