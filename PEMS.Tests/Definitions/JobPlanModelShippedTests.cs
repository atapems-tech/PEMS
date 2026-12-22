using System.Text.Json.Nodes;
using PEMS.Application.Numbering;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1): what the job plan service did (create with the number JP-sequence, update, the one-row read of the edit form) is data of the model work.job-plan now: record.create,
/// record.update and a record source that fills the form. Spec tests on the shipped definitions.
/// </summary>
public sealed class JobPlanModelShippedTests
{
    private static JsonObject Flat() => ShippedDefinitions.Payload("model", "work.job-plan");

    private static RecordType Type() => ModelRecords.Parse("work", "job-plan", Flat());

    [Fact]
    public void The_model_adopts_the_job_plans_table_with_the_columns_the_service_wrote()
    {
        var adopt = (JsonObject)Flat()["adopt"]!;   // the flat payload the engines read: storage.adopt is adopt
        Assert.Equal("JobPlan", (string?)adopt["entity"]);
        Assert.True((bool)adopt["write"]!);
        var entity = typeof(PEMS.Domain.Entities.JobPlan);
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
    public void The_title_is_required_and_the_two_safety_flags_start_off()
    {
        var type = Type();
        Assert.True(type.Field("title")!.Required);
        Assert.False(type.Field("permit-required")!.Default!.GetValue<bool>());
        Assert.False(type.Field("loto-required")!.Default!.GetValue<bool>());
    }

    [Fact]
    public void The_number_is_the_one_the_numbering_service_made()
    {
        var pattern = Type().Field("job-plan-number")!.Numbering!;
        var parts = NumberTokens.Parse(pattern, out var error)!;
        Assert.Null(error);
        Assert.True(RecordNumbers.IsComposed(pattern));
        Assert.StartsWith("JP-", pattern);
        var counter = parts.Single(p => p.Kind == "counter");
        Assert.Equal("JobPlan", counter.Text);   // the platform counter of the old service (scope GLOBAL, no year in the number): the sequence goes on
        Assert.Equal(4, counter.Width);
        Assert.Contains("GLOBAL", pattern);
        Assert.DoesNotContain("{yyyy}", pattern);
        Assert.Contains(Type().UniqueRules!, r => r["fields"]!.AsArray().Single()!.GetValue<string>() == "job-plan-number");
    }

    [Fact]
    public void Create_and_edit_are_record_writes_of_the_model_under_the_old_permissions()
    {
        var type = Type();
        var create = ShippedDefinitions.Payload("action", "job-plan-create");
        Assert.Equal("record.create", (string?)create["handler"]);
        Assert.Equal("JobPlan.Create", (string?)create["permission"]);
        Assert.Equal("work.job-plan", (string?)create["parameters"]!["recordType"]);

        var edit = ShippedDefinitions.Payload("action", "job-plan-edit");
        Assert.Equal("action.steps", (string?)edit["handler"]);
        Assert.Equal("JobPlan.Edit", (string?)edit["permission"]);
        var step = (JsonObject)((JsonArray)edit["parameters"]!["steps"]!).Single()!;
        Assert.Equal("record.update", (string?)step["handler"]);
        Assert.Equal("work.job-plan", (string?)step["parameters"]!["recordType"]);
        Assert.Equal("field:jobPlanId", (string?)step["values"]!["id"]);

        var fields = ShippedDefinitions.Payload("form", "job-plan")["fields"]!.AsArray().Select(f => (string)f!["name"]!).Where(n => n != "jobPlanId").ToList();
        foreach (var map in new[] { (JsonObject)create["parameters"]!["map"]!, (JsonObject)step["parameters"]!["map"]! })
        {
            Assert.Equal(fields.Order(), map.Select(m => m.Key).Order());   // every field of the form is written, and nothing else
            Assert.All(map.Select(m => (string?)m.Value), slug => Assert.NotNull(type.Field(slug!)));
            Assert.DoesNotContain("job-plan-number", map.Select(m => (string?)m.Value));   // the number is the engine's
        }

        // the rights are the old ones: rows for a holder of View or Edit, the create and the edit behind their own permission (named row gates of the two writes)
        var access = Flat();   // flat: the access section's rowAccess and gates are properties of the payload
        Assert.Contains(access["rowAccess"]!["rules"]!.AsArray(), r => (string?)r!["permission"] == "JobPlan.View");
        Assert.Equal("JobPlan.Create", (string?)access["gates"]!["create"]!["permission"]);
        Assert.Equal("JobPlan.Edit", (string?)access["gates"]!["edit"]!["permission"]);
        Assert.Equal("create", (string?)create["parameters"]!["gate"]);
        Assert.Equal("edit", (string?)step["parameters"]!["gate"]);
    }

    [Fact]
    public void The_edit_form_is_filled_from_a_record_source_that_answers_the_form_field_names()
    {
        var form = PEMS.Application.Definitions.FormModes.Apply(ShippedDefinitions.Payload("form", "job-plan"), "edit").AsObject();
        var load = (JsonObject)form["load"]!;
        Assert.Equal("job-plan-form", (string?)load["source"]);
        Assert.Equal("param:jobPlanId", (string?)load["args"]!["id"]);
        Assert.Null(load["model"]);

        var source = ShippedDefinitions.Payload("data-source", "job-plan-form");
        Assert.Equal("record", (string?)source["provider"]);
        Assert.Equal("JobPlan.Edit", (string?)source["permission"]);
        var parameters = (JsonObject)source["parameters"]!;
        Assert.Equal("work.job-plan", (string?)parameters["recordType"]);
        var type = Type();
        var names = parameters["fields"]!.AsArray().Select(f => (string)f!).ToList();
        Assert.All(names, n => Assert.NotNull(type.Field(n)));
        var renamed = ((JsonObject)parameters["as"]!).ToDictionary(a => (string)a.Value!, a => a.Key);
        var answered = names.Select(n => renamed.GetValueOrDefault(n, n)).ToHashSet();
        foreach (var f in form["fields"]!.AsArray().Select(f => (string)f!["name"]!).Where(n => n != "jobPlanId")) Assert.Contains(f, answered);
    }

    [Fact]
    public void No_shipped_definition_calls_a_job_plan_operation_any_more()
    {
        foreach (var kind in new[] { "module", "model", "screen" })
            foreach (var file in Directory.EnumerateFiles(Path.Combine(ShippedDefinitions.Folder, kind), "*.json", SearchOption.AllDirectories))
                Assert.DoesNotContain("\"model\": \"JobPlan\"", File.ReadAllText(file));
    }
}
