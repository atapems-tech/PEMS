using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1420: the shipped models an administrator edits: every field a slug over its old column, the permissions as before, and one list of choices for the forms and filters.</summary>
public sealed partial class EditableModelsShippedTests
{
    [GeneratedRegex(@"""(?:/d/)?(?<model>[a-z][a-z0-9-]*\.[a-z][a-z0-9-]*)\.(?<field>[a-z][a-z0-9-]*)\.options""")]
    private static partial Regex OptionSource();

    private static readonly string[] Users = ["form", "page", "data-source", "action", "workflow", "record-type"];

    private static readonly IReadOnlyList<(string Key, JsonObject Payload)> Named =
        ShippedDefinitions.All("model").Select(d => (d.Key, (JsonObject)d.Envelope["payload"]!)).Where(m => ModelRights.NamedOf(m.Item2).Count > 0 && m.Item2["legacy"] is not null).ToList();

    private static RecordType Type(string key) => ModelRecords.Parse(key.Split('.')[0], key.Split('.')[1], ShippedDefinitions.Payload("model", key));

    [Fact]
    public void A_model_that_was_a_record_type_keeps_its_table_columns_and_permissions()
    {
        Assert.True(Named.Count >= 20);
        foreach (var (key, payload) in Named)
        {
            Assert.Empty(new ModelDefinitionKind().Validate(payload.ToJsonString(), new DefinitionLimits()));
            var slugs = payload["fields"]!.AsArray().Select(f => (string?)f!["slug"]).ToList();
            Assert.DoesNotContain(null, slugs);
            var legacy = ModelLegacy.Parse(payload["legacy"]);
            Assert.All(legacy!.Columns.Values, slug => Assert.Contains(slug, slugs));
            Assert.Empty(ModelPermissions.Of(key, null, null, payload.ToJsonString()));
        }
    }

    [Fact]
    public void No_shipped_definition_still_asks_for_a_record_type_a_model_replaced()
    {
        var replaced = Named.Select(m => $"\"recordType\":\"{ModelLegacy.Parse(m.Payload["legacy"])!.RecordType}\"").ToList();
        Assert.Empty(Users.Where(k => k != "workflow").SelectMany(k => ShippedDefinitions.All(k)).SelectMany(d => replaced.Where(r => d.PayloadJson.Contains(r, StringComparison.Ordinal)).Select(r => $"{d.Kind} {d.Key}: {r}")));
    }

    [Fact]
    public async Task Every_list_a_shipped_form_or_filter_takes_from_a_model_has_options()
    {
        var kinds = new[] { "model", "workflow" };
        var store = new DerivedModelStore(new StubDefinitionStore([.. kinds.SelectMany(k => ShippedDefinitions.All(k)).Select(d => new PublishedDefinition(d.Kind, d.Key, d.AppKey, 1, d.PayloadJson, "h", d.Envelope["title"]?.ToJsonString()))]));
        var asked = Users.SelectMany(k => ShippedDefinitions.All(k)).SelectMany(d => OptionSource().Matches(d.PayloadJson).Select(m => (Model: m.Groups["model"].Value, Field: m.Groups["field"].Value, Place: $"{d.Kind} {d.Key}"))).ToList();
        Assert.True(asked.Count > 60);
        foreach (var (model, field, place) in asked.DistinctBy(a => (a.Model, a.Field)))
        {
            var held = Type(model).Field(field);
            Assert.True(held is not null, $"{place}: {model} has no field {field}");
            if (held!.Type == "lookup") continue;   // the rows of its target
            var source = await store.GetPublishedAsync("data-source", $"{model}.{field}.options");
            Assert.True(source is not null && JsonNode.Parse(source.PayloadJson)!["items"]!.AsArray().Count > 0, $"{place}: {model}.{field} lists nothing");
        }
    }

    [Theory]
    [InlineData("assets.alarm", "alarm-type", "High|Low|HighHigh|LowLow")]
    [InlineData("supply.avl-version", "status", "Active|Draft|Superseded")]
    [InlineData("supply.vendor-qualification", "new-status", "NotQualified|Pending|Qualified|Suspended|Expired")]
    [InlineData("production.product", "category", "FinishedGood|Intermediate|ByProduct")]
    [InlineData("work.pm-plan", "trigger-type", "Calendar|Meter|Both")]
    [InlineData("barcode.identity", "symbology", "Code128|QR")]
    [InlineData("km.lesson", "impact", "3|2|1|0")]
    [InlineData("km.suggestion", "confidence", "1|0.8|0.5")]
    [InlineData("corp-strategy.measurement", "quarter", "1|2|3|4")]
    public void The_choices_of_a_field_hold_the_words_of_its_table(string model, string field, string values)
        => Assert.Equal(values.Split('|'), Type(model).Field(field)!.Choices!.Select(c => c.Value));

    [Theory]   // SCRUM-1425: with the limits as delivered every level is the one the formula had before
    [InlineData("km.limits", "km.critical-item", "priority", "loss-risk", "7|3 8|2 14|2 15|1")]
    [InlineData("km.limits", "km.key-employee", "transfer-priority", "remaining-years", "1|1 2|2 4|2 5|3")]
    [InlineData("corp-strategy.limits", "corp-strategy.cycle", "ie-column", "ife", "1.99|3 2|2 2.99|2 3|1")]
    [InlineData("corp-strategy.limits", "corp-strategy.cycle", "ie-row", "efe", "1.99|3 2|2 2.99|2 3|1")]
    [InlineData("erm.limits", "erm.audit", "result", "score", "59|INEFFECTIVE 60|WEAK 70|ACCEPTABLE 80|GOOD 89|GOOD 90|VERY_GOOD")]
    public void The_limits_as_delivered_give_the_levels_as_before(string limits, string model, string field, string from, string levels)
    {
        var settings = RecordRules.Unsaved(Type(limits))!;
        var computed = Type(model).Field(field)!;
        Assert.Equal(limits, computed.ComputeSettings!.Key);
        foreach (var (given, level) in levels.Split(' ').Select(l => (l.Split('|')[0], l.Split('|')[1])))
        {
            var row = new Dictionary<string, object?>(StringComparer.Ordinal) { [from] = decimal.Parse(given, System.Globalization.CultureInfo.InvariantCulture) };
            Assert.Null(RecordComputed.Apply(Type(model) with { Fields = [computed] }, row, "u", new DateTime(2026, 12, 26), new Dictionary<string, IReadOnlyDictionary<string, object?>> { [limits] = settings }));
            Assert.Equal(level, EntityJson.Show(row[field]));
        }
    }
}
