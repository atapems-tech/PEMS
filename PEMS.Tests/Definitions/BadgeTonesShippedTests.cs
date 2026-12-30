using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;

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

    [Theory]
    [InlineData("admin.change-set", "statusText", "status")]
    [InlineData("admin.change-set", "severityText", "severity")]
    [InlineData("documents.item", "statusText", "statusKey")]
    [InlineData("correspondence.letter", "reason", "reasonKey")]
    public void A_translated_state_takes_its_tone_from_the_row(string file, string key, string field)
        => Assert.Contains(Badges(), b => b.Place == file + ": " + key && (string?)b.Column["toneField"] == field);
}
