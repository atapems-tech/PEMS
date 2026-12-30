using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using static PEMS.Application.Definitions.JsonText;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1417: the colour of a badge in a list comes from its definition: a column that shows a state says its tones in words the grid knows, and a translated text takes them from a property of the row.</summary>
public sealed class BadgeTonesShippedTests
{
    private static readonly string[] Known = ["success", "danger", "warning", "info", "primary", "accent", "neutral"];
    private static readonly string[] States = ["status", "statusText", "severityText", "decision", "reason"];

    private static IEnumerable<JsonObject> Objects(JsonNode? node) => node switch
    {
        JsonObject o => o.SelectMany(p => Objects(p.Value)).Prepend(o),
        JsonArray a => a.SelectMany(Objects),
        _ => [],
    };

    /// <summary>The definition of a file with its shared pieces written out: two lists may take their columns from one.</summary>
    private static JsonNode? Whole(JsonNode? file) => file?["payload"] is JsonObject payload ? SharedPieces.Whole(payload, []) : file;

    private static string? Name(JsonObject column) => (string?)(column["key"] ?? column["field"]);   // SCRUM-1443: a column of a part names the field it takes its title from

    private static List<(string Place, JsonObject Column)> Badges()
        => Directory.EnumerateFiles(ShippedDefinitions.Folder, "*.json", SearchOption.AllDirectories)
            .SelectMany(f => Objects(Whole(JsonNode.Parse(File.ReadAllText(f)))).Where(o => o["columns"] is JsonArray).SelectMany(o => o["columns"]!.AsArray().OfType<JsonObject>())
                .Where(c => c["type"] is JsonValue t && t.TryGetValue<string>(out var type) && type == "badge")
                .Select(c => (Path.GetFileNameWithoutExtension(f) + ": " + Name(c), c))).ToList();

    [Fact]
    public void A_state_column_says_its_tones()
        => Assert.Empty(Badges().Where(b => States.Contains(Name(b.Column)) && b.Column["tones"] is not JsonObject { Count: > 0 }).Select(b => b.Place));

    [Fact]
    public void Every_tone_is_one_the_grid_draws()
        => Assert.Empty(Badges().SelectMany(b => (b.Column["tones"] as JsonObject ?? []).Where(t => !Known.Contains((string?)t.Value)).Select(t => $"{b.Place} {t.Key}: {t.Value}")));

    /// <summary>SCRUM-1535: the row keeps the word it holds, the reader sees the title of the choice, and no definition repeats which field that is.</summary>
    [Fact]
    public void A_choice_in_a_list_shows_its_title_without_a_word_in_the_definition()
    {
        var status = Objects(ShippedDefinitions.Payload("page", "equipments")).Single(o => (string?)o["key"] == "status" && o["tones"] is JsonObject);
        Assert.Equal("assets.equipment.status", (string?)status["labels"]);
        Assert.DoesNotContain(Badges(), b => b.Place == "assets.equipment: status" && b.Column.ContainsKey("labels"));
    }

    private static string? Key(JsonNode? address) => Str(address) is { } text && text.StartsWith("/d/", StringComparison.Ordinal) ? text[3..].Split('?', '/')[0] : null;

    private static IEnumerable<JsonObject> Toned(JsonNode? node) => Objects(node).Where(o => o["tones"] is JsonObject);

    /// <summary>The coloured badges of the tables and record heads of a page, each with the source of its rows.</summary>
    private static IEnumerable<(string Source, JsonObject Badge)> Coloured(JsonNode? page)
        => Objects(page).SelectMany(o => (Key(o["url"]) is { } rows ? Toned(o["columns"]).Select(b => (rows, b)) : [])
            .Concat(Key(o["bindings"]?["record"]?["source"]) is { } record ? Toned(o["inputs"]).Select(b => (record, b)) : []));

    /// <summary>The words a source gives under a name: none for a title in the language of the reader, null for a value no field or text lists.</summary>
    private static IReadOnlyCollection<string>? Words(string source, string name)
    {
        if (!ShippedDefinitions.Exists("data-source", source) || ShippedDefinitions.Payload("data-source", source)["parameters"] is not JsonObject asked) return null;
        if (asked["stages"] is JsonArray stages)
            return stages.OfType<JsonObject>().Any(s => s["select"] is JsonObject kept ? Str(kept[name]) != name : s["union"] is null && Objects(s).Any(o => o.ContainsKey(name)))
                || Str(asked["source"]) is not { } first ? null : Words(first, name);
        name = Str((asked["as"] as JsonObject)?[name]) ?? name;
        JsonObject? Named(string list) => (asked[list] as JsonArray ?? []).OfType<JsonObject>().LastOrDefault(o => Str(o["name"]) == name);
        if (Named("computed") is { } added)
            return (added["texts"] as JsonObject)?.Where(t => Str(t.Value?["fa"]) == Str(t.Value?["en"])).Select(t => Str(t.Value?["en"])!).ToList();
        if (Str(asked["model"])?.Split('.') is not [var module, var model]) return null;
        var type = ModelRecords.Parse(module, model, ShippedDefinitions.Payload("model", $"{module}.{model}"));
        var title = Named("lookups");
        if (type.Field(Str(title?["field"]) ?? name) is not { } field) return null;
        var flow = field.Type == "status" && ShippedDefinitions.Exists("flow", type.FlowKey) ? ShippedDefinitions.Payload("flow", type.FlowKey).ToJsonString() : null;
        var held = ParameterSettings.ChoicesOf(type, field, flow).Select(c => field.Type == "status" ? c.Slug : c.Value).ToList();
        return held.Count == 0 ? null : title is null ? held : [];
    }

    /// <summary>A tone for a word the rows never hold colours nothing. A column that shows a title names the field beside it in <c>toneField</c>.</summary>
    [Fact]
    public void Every_tone_belongs_to_a_word_the_rows_hold()
    {
        var badges = ShippedDefinitions.All("page").SelectMany(p => Coloured(p.Payload).Select(b => (Page: p.Key, b.Source, b.Badge, Name: Str(b.Badge["toneField"]) ?? Name(b.Badge)!)))
            .Select(b => (b.Page, b.Name, b.Badge, Words: Words(b.Source, b.Name))).Where(b => b.Words is not null).ToList();
        Assert.True(badges.Count > 20, $"{badges.Count} badges over a field");
        Assert.Empty(badges.SelectMany(b => ((JsonObject)b.Badge["tones"]!).Where(t => !b.Words!.Contains(t.Key)).Select(t => $"{b.Page}: {b.Name} is never '{t.Key}'")).Distinct());
    }

    /// <summary>A word a read works out ('Unscheduled', NOT_READY) is a word of the program: the reader sees its title, the row keeps the word.</summary>
    [Theory]
    [InlineData("component", "production-schedule-schedule", "scheduleHealth", "Unscheduled")]
    [InlineData("component", "production-order-shortage", "status", "Shortage")]
    [InlineData("component", "production-run-variance", "status", "Unplanned")]
    [InlineData("component", "replenishment-history", "action", "SentToProcurement")]
    [InlineData("component", "cmms-readiness-equipment", "jobPlan", "MISSING_MASTER_DATA")]
    [InlineData("component", "strategy-bulk-assign", "conflict", "CriticalityBlocks")]
    [InlineData("component", "pc-request-approvals", "action", "OrgResolutionRequired")]
    [InlineData("page", "reliability-ram", "dataStatus", "INSUFFICIENT_DATA")]
    [InlineData("page", "instrument-passport", "calibrationStatus", "DueSoon")]
    [InlineData("page", "reliability-dashboard", "liveTelemetryStatus", "NOT_READY")]
    public void A_word_a_read_works_out_is_shown_by_its_title(string kind, string key, string column, string word)
    {
        var shown = Objects(ShippedDefinitions.Payload(kind, key)).Where(o => Name(o) == column && (o["header"] ?? o["label"] ?? o["labels"]) is not null).ToList();
        Assert.NotEmpty(shown);
        Assert.All(shown, o => Assert.NotNull(o["labels"]?[word]?["fa"]));
    }
}
