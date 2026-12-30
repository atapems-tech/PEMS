using System.Text.Json.Nodes;
using PEMS.Application.Numbering;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250: the job plan model: its stored table, its number, the rights of its writes, and the fields its form writes and reads.
/// </summary>
public sealed class JobPlanModelShippedTests
{
    private static JsonObject Flat() => ShippedDefinitions.Payload("model", "work.job-plan");

    private static RecordModel Type() => ModelRecords.Parse("work", "job-plan", Flat());

    [Fact]
    public void The_model_stands_on_the_stored_job_plans_table_and_its_columns()
    {
        var adopt = (JsonObject)Flat()["adopt"]!;   // the flat payload the engines read: storage.adopt is adopt
        Assert.Equal("JobPlan", (string?)adopt["entity"]);
        Assert.True((bool)adopt["write"]!);
        var entity = typeof(JobPlan);
        foreach (var (slug, column) in (JsonObject)adopt["columns"]!)
        {
            Assert.NotNull(entity.GetProperty((string)column!));
            Assert.NotNull(Type().Field(slug));
        }
        Assert.Equal(["Title", "Scope", "EstimatedDurationHours", "SafetyRequirements", "EquipmentClassId", "PermitRequired", "LOTORequired", "JobPlanNumber"],
            new[] { "title", "scope", "estimated-duration-hours", "safety-requirements", "equipment-class", "permit-required", "loto-required", "job-plan-number" }.Select(s => (string)adopt["columns"]![s]!));
        var system = (JsonObject)adopt["system"]!;
        Assert.Equal("CreatedBy", (string?)system["created-by"]);
        Assert.Equal("ModifiedBy", (string?)system["updated-by"]);
        Assert.Equal("IsActive", (string?)system["is-active"]);
    }

    [Fact]
    public void The_number_goes_on_from_the_stored_counter_and_is_unique()
    {
        var pattern = Type().Field("job-plan-number")!.Numbering!;
        var parts = NumberTokens.Parse(pattern, out var error)!;
        Assert.Null(error);
        Assert.True(RecordNumbers.IsComposed(pattern));
        Assert.StartsWith("JP-", pattern);
        var counter = parts.Single(p => p.Kind == "counter");
        Assert.Equal("JobPlan", counter.Text);   // the counter an installation already has (scope GLOBAL, no year in the number): the sequence goes on
        Assert.Equal(4, counter.Width);
        Assert.Contains("GLOBAL", pattern);
        Assert.DoesNotContain("{yyyy}", pattern);
        Assert.Contains(Type().UniqueRules!, r => r["fields"]!.AsArray().Single()!.GetValue<string>() == "job-plan-number");
    }

    [Fact]
    public void Creating_and_editing_ask_their_own_right_and_write_every_field_of_the_form_but_not_the_number()
    {
        var type = Type();
        var create = ShippedDefinitions.Payload("action", "job-plan-create");
        Assert.Equal("JobPlan.Create", (string?)create["permission"]);

        var edit = ShippedDefinitions.Payload("action", "job-plan-edit");
        Assert.Equal("JobPlan.Edit", (string?)edit["permission"]);
        var step = (JsonObject)((JsonArray)edit["parameters"]!["steps"]!).Single()!;

        var fields = ShippedDefinitions.Payload("form", "job-plan")["fields"]!.AsArray().Select(f => (string)f!["name"]!).Where(n => n != "jobPlanId").ToList();
        foreach (var map in new[] { (JsonObject)create["parameters"]!["map"]!, (JsonObject)step["parameters"]!["map"]! })
        {
            Assert.Equal(fields.Order(), map.Select(m => m.Key).Order());   // every field of the form is written, and nothing else
            Assert.All(map.Select(m => (string?)m.Value), slug => Assert.NotNull(type.Field(slug!)));
            Assert.DoesNotContain("job-plan-number", map.Select(m => (string?)m.Value));   // the number is the engine's
        }

        // rows for a holder of View or Edit, the create and the edit behind their own permission (named row gates of the two writes)
        var access = Flat();   // flat: the access section's rowAccess and gates are properties of the payload
        Assert.Contains(access["rowAccess"]!["rules"]!.AsArray(), r => (string?)r!["permission"] == "JobPlan.View");
        Assert.Equal("JobPlan.Create", (string?)access["gates"]!["create"]!["permission"]);
        Assert.Equal("JobPlan.Edit", (string?)access["gates"]!["edit"]!["permission"]);
        Assert.Equal("create", (string?)create["parameters"]!["gate"]);
        Assert.Equal("edit", (string?)step["parameters"]!["gate"]);
    }

    [Fact]
    public void The_edit_form_is_filled_by_a_source_that_answers_every_field_of_it()
    {
        var form = PEMS.Application.Definitions.FormModes.Apply(ShippedDefinitions.Payload("form", "job-plan"), "edit").AsObject();
        var load = (JsonObject)form["load"]!;
        Assert.Equal("job-plan-form", (string?)load["source"]);
        Assert.Equal("param:jobPlanId", (string?)load["args"]!["id"]);

        var source = ShippedDefinitions.Payload("data-source", "job-plan-form");
        Assert.Equal("JobPlan.Edit", (string?)source["permission"]);
        var parameters = (JsonObject)source["parameters"]!;
        var type = Type();
        var names = parameters["fields"]!.AsArray().Select(f => (string)f!).ToList();
        Assert.All(names, n => Assert.NotNull(type.Field(n)));
        var renamed = ((JsonObject)parameters["as"]!).ToDictionary(a => (string)a.Value!, a => a.Key);
        var answered = names.Select(n => renamed.GetValueOrDefault(n, n)).ToHashSet();
        foreach (var f in form["fields"]!.AsArray().Select(f => (string)f!["name"]!).Where(n => n != "jobPlanId")) Assert.Contains(f, answered);
    }
}
