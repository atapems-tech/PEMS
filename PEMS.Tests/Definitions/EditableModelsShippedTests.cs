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
    [InlineData("core.avl-version", "status", "Active|Draft|Superseded")]
    [InlineData("core.vendor-qualification", "new-status", "NotQualified|Pending|Qualified|Suspended|Expired")]
    [InlineData("production.product", "category", "FinishedGood|Intermediate|ByProduct")]
    [InlineData("work.pm-plan", "trigger-type", "Calendar|Meter|Both")]
    [InlineData("barcode.identity", "symbology", "Code128|QR")]
    public void The_choices_of_a_field_hold_the_words_of_its_table(string model, string field, string values)
        => Assert.Equal(values.Split('|'), Type(model).Field(field)!.Choices!.Select(c => c.Value));
}
