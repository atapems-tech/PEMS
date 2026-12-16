using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1302 (E1-A8 of SCRUM-1250): a lookup of a model may be filtered by another field of the model (<c>filter</c>, a cascading lookup). The derived form reloads its choices from the
/// target's <c>options-grid</c> (FormEngine <c>dependsOn</c>), and the save checks it through a rule synthesized for the record engine's <see cref="RecordRules"/>. Synthetic data only.
/// </summary>
public sealed class ModelLookupFilterTests
{
    private const string Ticket = """
        { "titleField": "subject",
          "fields": [
            { "slug": "subject", "type": "text", "maxLength": 200, "title": { "fa": "موضوع", "en": "Subject" } },
            { "slug": "approach", "type": "choice", "title": { "fa": "رویکرد", "en": "Approach" },
              "choices": [ { "slug": "pdca", "title": { "fa": "PDCA", "en": "PDCA" } }, { "slug": "dmaic", "title": { "fa": "DMAIC", "en": "DMAIC" } } ] },
            { "slug": "stage", "type": "lookup", "target": "desk.stage", "filter": { "approach": "approach" }, "title": { "fa": "مرحله", "en": "Stage" } } ] }
        """;

    private const string Stage = """
        { "titleField": "name",
          "fields": [
            { "slug": "name", "type": "text", "maxLength": 100, "title": { "fa": "نام", "en": "Name" } },
            { "slug": "approach", "type": "choice", "title": { "fa": "رویکرد", "en": "Approach" },
              "choices": [ { "slug": "pdca", "title": { "fa": "PDCA", "en": "PDCA" } }, { "slug": "dmaic", "title": { "fa": "DMAIC", "en": "DMAIC" } } ] } ] }
        """;

    private const string Approach = """
        { "titleField": "name", "fields": [ { "slug": "name", "type": "text", "maxLength": 100, "title": { "fa": "نام", "en": "Name" } } ] }
        """;

    private static IReadOnlyList<DefinitionFieldError> Check(string payload) => new ModelDefinitionKind().Validate(payload, new DefinitionLimits());

    private static PublishedDefinition Model(string key, string payload) => new(SlugKinds.Model, key, "core", 1, payload, "h-" + key, """{ "fa": "آزمون", "en": "Test" }""");

    private sealed class Store(params PublishedDefinition[] definitions) : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult(definitions.FirstOrDefault(d => d.Kind == kind && d.Key == key));
        public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<PublishedDefinition>>(definitions.Where(d => d.Kind == kind).ToList());
    }

    [Fact]
    public void A_lookup_may_be_filtered_by_another_field()
    {
        Assert.Empty(Check(Ticket));
        var stage = ModelRecords.Parse("desk", "ticket", Ticket).Field("stage")!;
        Assert.Equal("approach", stage.Filter!["approach"]);
        Assert.Null(ModelRecords.Parse("desk", "ticket", Ticket).Field("approach")!.Filter);
    }

    public static TheoryData<string, string, string> BadFilters => new()
    {
        { Ticket.Replace("\"maxLength\": 200, \"title\"", "\"maxLength\": 200, \"filter\": { \"approach\": \"approach\" }, \"title\"", StringComparison.Ordinal), "/fields/0/filter", "wrong-type" },
        { Ticket.Replace("{ \"approach\": \"approach\" }", "{ \"approach\": \"phase\" }", StringComparison.Ordinal), "/fields/2/filter/approach", "unknown-field" },
        { Ticket.Replace("{ \"approach\": \"approach\" }", "{ \"approach\": \"stage\" }", StringComparison.Ordinal), "/fields/2/filter/approach", "self-reference" },
        { Ticket.Replace("{ \"approach\": \"approach\" }", "{ \"a\": \"approach\", \"b\": \"approach\", \"c\": \"approach\", \"d\": \"approach\" }", StringComparison.Ordinal), "/fields/2/filter", "too-many" },
        { Ticket.Replace("{ \"approach\": \"approach\" }", "{ \"Approach_X\": \"approach\" }", StringComparison.Ordinal), "/fields/2/filter/Approach_X", "slug" },
        { Ticket.Replace("{ \"approach\": \"approach\" }", "[ \"approach\" ]", StringComparison.Ordinal), "/fields/2/filter", "wrong-type" },
    };

    [Theory]
    [MemberData(nameof(BadFilters))]
    public void A_bad_filter_is_refused(string payload, string pointer, string code)
        => Assert.Contains(Check(payload), e => e.Pointer == pointer && e.Code == code);

    [Fact]
    public void The_derived_form_reloads_the_stage_when_the_approach_changes()
    {
        var info = ModelInfo.From(Model("desk.ticket", Ticket))!;
        var form = ModelDefaults.Form(info);
        var fields = form["fields"]!.AsArray().Select(f => f!.AsObject()).ToList();
        var stage = fields.Single(f => (string?)f["name"] == "stage");
        Assert.Equal("approach", (string?)stage["dependsOn"]);
        Assert.Equal("desk.stage.options-grid", (string?)stage["dependsSource"]);
        Assert.Equal("approach", (string?)stage["dependsArg"]);
        Assert.Equal("desk.stage.options", (string?)stage["optionsFrom"]);   // the full list stays the one the server checks the post against
        var at = "/fields/" + fields.IndexOf(stage);
        Assert.DoesNotContain(new FormDefinitionKind().Validate(form.ToJsonString(), new DefinitionLimits()), e => e.Pointer.StartsWith(at, StringComparison.Ordinal));
    }

    [Fact]
    public void A_form_that_leaves_the_own_field_out_keeps_the_full_list()
    {
        var info = ModelInfo.From(Model("desk.ticket", Ticket))!;
        var form = ModelDefaults.Form(info, ScreenArrangement.From(JsonNode.Parse("""{ "purpose": "form", "fields": ["subject", "stage"] }""")!.AsObject()));
        var stage = form["fields"]!.AsArray().Select(f => f!.AsObject()).Single(f => (string?)f["name"] == "stage");
        Assert.Null(stage["dependsOn"]);
        Assert.Equal("desk.stage.options", (string?)stage["optionsFrom"]);
    }

    [Fact]
    public void A_stage_of_another_approach_breaks_the_synthesized_rule()
    {
        var type = ModelRecords.Parse("desk", "ticket", Ticket);
        var rule = Assert.Single(type.Rules!);
        Assert.Equal("stage", rule.Field);
        Assert.Equal("stage", rule.Lookups[ModelRecords.FilterLookup]);
        var settings = new Dictionary<string, IReadOnlyDictionary<string, object?>>();
        var counts = new Dictionary<RecordRule, IReadOnlyDictionary<string, object?>>();
        IReadOnlyDictionary<RecordRule, IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>>> Looked(IReadOnlyDictionary<string, object?>? row)
            => new Dictionary<RecordRule, IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>>>
            {
                [rule] = row is null ? new Dictionary<string, IReadOnlyDictionary<string, object?>>() : new Dictionary<string, IReadOnlyDictionary<string, object?>> { ["f"] = row },
            };
        var values = new Dictionary<string, object?> { ["approach"] = "pdca", ["stage"] = 7 };
        Assert.Same(rule, RecordRules.Broken(type.Rules!, values, settings, counts, DateTime.Today, Looked(new Dictionary<string, object?> { ["approach"] = "dmaic" })));
        Assert.Null(RecordRules.Broken(type.Rules!, values, settings, counts, DateTime.Today, Looked(new Dictionary<string, object?> { ["approach"] = "pdca" })));
        Assert.Null(RecordRules.Broken(type.Rules!, values, settings, counts, DateTime.Today, Looked(null)));   // a missing row is A6's (requireActive), not this rule's
        // numbers compare as numbers (a lookup filtered by a lookup)
        Assert.Same(rule, RecordRules.Broken(type.Rules!, new Dictionary<string, object?> { ["approach"] = 1 }, settings, counts, DateTime.Today, Looked(new Dictionary<string, object?> { ["approach"] = 2 })));
        var message = RecordRules.MessageOf(rule);
        Assert.Equal("This Stage does not belong to the chosen Approach.", message.Resolve(CultureInfo.GetCultureInfo("en")));
        Assert.Contains("مرحله", message.Resolve(CultureInfo.GetCultureInfo("fa")), StringComparison.Ordinal);
    }

    [Fact]
    public void The_model_rules_come_first_and_stay_as_they_are()
    {
        var payload = Ticket.TrimEnd().TrimEnd('}') + """, "rules": [ { "when": "values.subject == 'x'", "message": { "fa": "نه", "en": "No" }, "field": "subject" } ] }""";
        Assert.Empty(Check(payload));
        var rules = ModelRecords.Parse("desk", "ticket", payload).Rules!;
        Assert.Equal(["subject", "stage"], rules.Select(r => r.Field).ToArray());
    }

    [Fact]
    public async Task The_options_grid_is_derived_only_for_a_filtered_target()
    {
        var store = new DerivedModelStore(new Store(Model("desk.ticket", Ticket), Model("desk.stage", Stage), Model("desk.approach", Approach)));
        var grid = JsonNode.Parse((await store.GetPublishedAsync("data-source", "desk.stage.options-grid"))!.PayloadJson)!;
        Assert.Equal("record", (string?)grid["provider"]);
        Assert.Equal("desk.stage.read", (string?)grid["permission"]);
        Assert.Equal("desk.stage", (string?)grid["parameters"]!["recordType"]);
        Assert.Equal(["approach", "name"], grid["parameters"]!["fields"]!.AsArray().Select(n => (string?)n).ToArray());
        Assert.Equal(("id", "name"), ((string?)grid["parameters"]!["value"], (string?)grid["parameters"]!["label"]));
        Assert.True((bool)grid["parameters"]!["where"]!["is-active"]!);
        Assert.Null(await store.GetPublishedAsync("data-source", "desk.approach.options-grid"));
        Assert.Null(await store.GetPublishedAsync("data-source", "desk.ticket.options-grid"));
    }

    [Fact]
    public async Task A_record_type_form_with_dependsOn_is_unchanged()
    {
        // a record type has no filter: its fields and rules read as before, and a stored form with dependsOn is served as it is
        const string project = """
            { "fields": [ { "name": "approach", "type": "text", "title": { "fa": "رویکرد", "en": "Approach" } },
                          { "name": "stageId", "type": "lookup", "target": "desk-stage", "title": { "fa": "مرحله", "en": "Stage" } } ] }
            """;
        Assert.Contains(new RecordTypeKind().Validate(project.Replace("\"target\": \"desk-stage\"", "\"target\": \"desk-stage\", \"filter\": { \"approach\": \"approach\" }", StringComparison.Ordinal), new DefinitionLimits()),
            e => e.Code == "unknown-property");
        var type = RecordTypeKind.Parse("desk-project", project);
        Assert.Null(type.Field("stageId")!.Filter);
        Assert.Null(type.Rules);
        const string form = """{ "id": "desk-project", "fields": [ { "name": "stageId", "kind": "select", "optionsFrom": "desk-stage-options", "dependsOn": "approach", "dependsSource": "desk-stage-by-approach", "dependsArg": "approach" } ] }""";
        var stored = new PublishedDefinition("form", "desk-project", "core", 1, form, "f1");
        Assert.Same(stored, await new DerivedModelStore(new Store(stored)).GetPublishedAsync("form", "desk-project"));
    }
}
