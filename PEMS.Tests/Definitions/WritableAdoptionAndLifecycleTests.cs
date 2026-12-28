using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1323 (fast wave W2-M), the two engine gaps the stream owns. G-WA: a writable adoption of a table that lacks some system columns names them null and is stamped with the ones it has; a
/// field may keep the values the entity stores while the model sees its slugs. G-2LEG: one flow from two old lifecycles, a transition limited to records started in the flow or carried over
/// without a start. Synthetic data only; the catalog is a fake.
/// </summary>
public sealed class WritableAdoptionAndLifecycleTests
{
    private const string Kpi = """
        { "adopt": { "entity": "KpiTarget", "columns": { "key": "KpiKey", "target": "TargetValue" },
                     "system": { "is-active": "IsActive", "created-at": "CreatedDate", "created-by": "CreatedBy", "updated-at": "ModifiedDate", "updated-by": "ModifiedBy" }, "write": true },
          "titleField": "key",
          "fields": [
            { "slug": "key", "type": "text", "maxLength": 60, "required": true, "title": { "fa": "کلید", "en": "Key" } },
            { "slug": "target", "type": "decimal", "precision": 18, "scale": 4, "title": { "fa": "هدف", "en": "Target" } } ] }
        """;

    private static IReadOnlyList<DefinitionFieldError> Check(string payload)
        => new ModelDefinitionKind(new EntityCatalog().Add<KpiTarget>("KpiTargetId", b => b.Read("Kpi.Read").Readable("KpiKey", "TargetValue", "IsActive", "CreatedDate")))
            .Validate(payload, new DefinitionLimits());

    [Fact]
    public void SCRUM_1323_a_writable_adoption_names_a_missing_system_column_null_and_never_leaves_one_out()
    {
        Assert.Empty(Check(Kpi));
        var withoutUpdatedAt = Kpi.Replace("\"updated-at\": \"ModifiedDate\"", "\"updated-at\": null", StringComparison.Ordinal);
        Assert.Contains("\"updated-at\": null", withoutUpdatedAt, StringComparison.Ordinal);
        Assert.Empty(Check(withoutUpdatedAt));
        // left out entirely is still refused: the definition says which columns the table lacks
        Assert.Contains(Check(Kpi.Replace(", \"updated-at\": \"ModifiedDate\"", "", StringComparison.Ordinal)), e => e.Pointer == "/adopt/system/updated-at" && e.Code == "required");
        // SCRUM-1250 (wave 2, P2): is-active and created-at may be null too (a table without them); left out they are still refused
        Assert.Empty(Check(Kpi.Replace("\"is-active\": \"IsActive\"", "\"is-active\": null", StringComparison.Ordinal)));
        Assert.Empty(Check(Kpi.Replace("\"created-at\": \"CreatedDate\"", "\"created-at\": null", StringComparison.Ordinal)));
        Assert.Contains(Check(Kpi.Replace("\"is-active\": \"IsActive\", ", "", StringComparison.Ordinal)), e => e.Pointer == "/adopt/system/is-active" && e.Code == "required");
    }

    [Fact]
    public void SCRUM_1323_a_field_may_keep_the_values_the_entity_stores()
    {
        var mapped = Kpi.Replace("\"key\": \"KpiKey\"", "\"key\": { \"column\": \"KpiKey\", \"values\": { \"under-review\": \"UnderReview\", \"draft\": \"Draft\" } }", StringComparison.Ordinal);
        Assert.Contains("\"column\": \"KpiKey\"", mapped, StringComparison.Ordinal);
        Assert.Empty(Check(mapped));
        Assert.Contains(Check(mapped.Replace("\"column\": \"KpiKey\"", "\"column\": \"TargetValue\"", StringComparison.Ordinal)), e => e.Pointer == "/adopt/columns/key/column");
        Assert.Contains(Check(mapped.Replace("\"draft\": \"Draft\"", "\"draft\": \"UnderReview\"", StringComparison.Ordinal)), e => e.Pointer == "/adopt/columns/key/values/draft");
        Assert.Contains(Check(mapped.Replace("\"under-review\": \"UnderReview\", \"draft\": \"Draft\"", "", StringComparison.Ordinal)), e => e.Pointer == "/adopt/columns/key/values");
        Assert.Contains(Check(mapped.Replace("\"values\":", "\"value\":", StringComparison.Ordinal)), e => e.Pointer == "/adopt/columns/key/value");

        var type = ModelRecords.Parse("adoptwa", "kpi-values", mapped);
        Assert.Equal("KpiKey", type.Adopt!.Values["key"].Column);
        Assert.Equal("UnderReview", type.Adopt.Values["key"].Values["under-review"]);
    }

    [Fact]
    public void SCRUM_1323_a_write_stores_the_entity_value_and_stamps_only_the_columns_the_table_has()
    {
        var type = ModelRecords.Parse("adoptwa", "kpi-stamp", Kpi);
        ModelAdoptions.Set(type.Key, new AdoptedTable("[dbo].[KpiTargets]", new Dictionary<string, string>
        {
            ["id"] = "[KpiTargetId]", ["key"] = "(CASE [KpiKey] WHEN N'UnderReview' THEN N'under-review' ELSE [KpiKey] END)", ["target"] = "[TargetValue]",
            ["is-active"] = "[IsActive]", ["created-at"] = "[CreatedDate]", ["updated-by"] = "[ModifiedBy]",
        })
        { Values = new Dictionary<string, AdoptedValues> { ["key"] = new("[KpiKey]", new Dictionary<string, string> { ["under-review"] = "UnderReview" }) } });

        Assert.Equal(", [ModifiedBy] = @p0", ModelAdoptions.Stamp(type, "@p0"));
        Assert.False(ModelAdoptions.HasSystem(type, "updated-at"));
        Assert.False(ModelAdoptions.HasSystem(type, "created-by"));
        Assert.True(ModelAdoptions.HasSystem(type, "created-at"));
        Assert.Equal(new (string, object?)[] { ("[KpiKey]", "UnderReview") }, ModelAdoptions.WriteColumns(type, "key", "under-review").ToArray());
        Assert.Equal(("[KpiKey]", (object?)"Other"), ModelAdoptions.WriteColumn(type, "key", "Other"));      // an unlisted value is written as given
        Assert.Equal(("[TargetValue]", (object?)4m), ModelAdoptions.WriteColumn(type, "target", 4m));

        // a model with its own table keeps every stamp
        var own = ModelRecords.Parse("adoptwa", "own", Kpi.Replace("\"adopt\"", "\"adopted-no\"", StringComparison.Ordinal));
        Assert.Equal(", [updated-at] = SYSUTCDATETIME(), [updated-by] = @p1", ModelAdoptions.Stamp(own, "@p1"));
        Assert.True(ModelAdoptions.HasSystem(own, "created-by"));
    }

    [Fact]
    public void SCRUM_1323_a_stored_value_reads_as_its_slug_and_an_unlisted_one_as_stored()
    {
        Assert.Equal("(CASE [Status] WHEN N'UnderReview' THEN N'under-review' WHEN N'O''Neil' THEN N'oneil' ELSE [Status] END)",
            ModelAdoptions.ValuesReadSql("[Status]", new Dictionary<string, string> { ["under-review"] = "UnderReview", ["oneil"] = "O'Neil" }));
        Assert.Equal("[Status]", ModelAdoptions.ValuesReadSql("[Status]", new Dictionary<string, string>()));
        Assert.Equal("UnderReview", new AdoptedValues("[Status]", new Dictionary<string, string> { ["under-review"] = "UnderReview" }).Stored("under-review"));
        Assert.Null(new AdoptedValues("[Status]", new Dictionary<string, string> { ["under-review"] = "UnderReview" }).Stored(null));
        // SCRUM-1350: a text column that takes no NULL names what it stores for no value
        var kept = AdoptedValues.Parse(System.Text.Json.Nodes.JsonNode.Parse("""{ "column": "[FromStatus]", "empty": "" }"""))!;
        Assert.Equal("", kept.Stored(null));
        Assert.Equal("Open", kept.Stored("Open"));
    }

    private const string TwoLifecycles = """
        { "slug": "request", "model": "request",
          "statuses": [
            { "slug": "draft", "title": { "en": "Draft", "fa": "پیش‌نویس" }, "initial": true },
            { "slug": "submitted", "title": { "en": "Submitted", "fa": "ثبت‌شده" } },
            { "slug": "under-review", "title": { "en": "Under review", "fa": "در حال بررسی" } } ],
          "transitions": [
            { "slug": "submit", "title": { "en": "Submit", "fa": "ارسال" }, "from": [ "draft" ], "to": "submitted", "start": true },
            { "slug": "start-review", "title": { "en": "Start review", "fa": "شروع بررسی" }, "from": [ "submitted" ], "to": "under-review", "lifecycle": "flow", "forbidInitiator": true },
            { "slug": "legacy-review", "title": { "en": "Under review", "fa": "در حال بررسی" }, "from": [ "submitted" ], "to": "under-review", "lifecycle": "legacy" } ] }
        """;

    [Fact]
    public void SCRUM_1323_a_transition_may_belong_to_one_lifecycle_of_the_record()
    {
        Assert.Empty(SlugWorkflowShape.Validate(JsonNode.Parse(TwoLifecycles)!.AsObject()));
        Assert.Contains(SlugWorkflowShape.Validate(JsonNode.Parse(TwoLifecycles.Replace("\"lifecycle\": \"legacy\"", "\"lifecycle\": \"old\"", StringComparison.Ordinal))!.AsObject()),
            e => e.Pointer == "/transitions/2/lifecycle");
        var flow = ModelFlow.Parse("desk.request", TwoLifecycles)!;
        Assert.Null(flow.Transitions.Single(t => t.Slug == "submit").Lifecycle);
        Assert.Equal("flow", flow.Transitions.Single(t => t.Slug == "start-review").Lifecycle);
        Assert.Equal("legacy", flow.Transitions.Single(t => t.Slug == "legacy-review").Lifecycle);

        Assert.True(ModelFlowActors.OfLifecycle(null, started: true));
        Assert.True(ModelFlowActors.OfLifecycle(null, started: false));
        Assert.True(ModelFlowActors.OfLifecycle("flow", started: true));
        Assert.False(ModelFlowActors.OfLifecycle("flow", started: false));
        Assert.True(ModelFlowActors.OfLifecycle("legacy", started: false));
        Assert.False(ModelFlowActors.OfLifecycle("legacy", started: true));
        Assert.False(ModelFlowActors.OfLifecycle("old", started: false));   // an unknown name is no lifecycle (fail closed)

        // a carried-over row is never a start row; the start (no transition) and a step marked start are
        Assert.False(ModelFlowActors.IsStartRow(flow, new Dictionary<string, object?> { ["transition"] = null, ["legacy"] = true }));
        Assert.True(ModelFlowActors.IsStartRow(flow, new Dictionary<string, object?> { ["transition"] = "submit", ["legacy"] = false }));
        Assert.False(ModelFlowActors.IsStartRow(flow, new Dictionary<string, object?> { ["transition"] = "legacy-review", ["legacy"] = false }));
    }
}
