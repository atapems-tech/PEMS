using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1350: the tasks, required skills and required materials of a work order are the models <c>work.order-task</c>, <c>work.order-skill</c> and <c>work.work-order-material</c> on their own tables; they
/// have no row in the entity catalog. The SHIPPED sources and actions of the details page read and write them with the rights, the texts and the column names they had. Pure: no database.
/// </summary>
public sealed class WorkOrderChildRowsShippedTests
{
    private const string View = "WorkOrder.View", Edit = "WorkOrder.Edit";
    private static readonly string[] Models = ["work.order-task", "work.order-skill", "work.work-order-material"];

    private static JsonObject Model(string key) => ShippedDefinitions.Payload("model", key);
    private static RecordType Type(string key) => ModelRecords.Parse(key.Split('.')[0], key.Split('.')[1], Model(key));
    private static List<JsonObject> Steps(string action) => ShippedDefinitions.Payload("action", action)["parameters"]!["steps"]!.AsArray().OfType<JsonObject>().ToList();
    private static JsonObject Source(string key) => ShippedDefinitions.Payload("data-source", key);
    private static string? S(JsonNode? node) => (string?)node;

    [Fact]
    public void The_tables_are_adopted_by_the_models_and_written_by_nothing_else()
    {
        var catalog = EntityCatalog.Default();
        foreach (var (model, table, entity) in new[]
        {
            ("work.order-task", "WorkOrderTasks", "WorkOrderTask"), ("work.order-skill", "RequiredSkills", "RequiredSkill"), ("work.work-order-material", "WorkOrderMaterials", "WorkOrderMaterial"),
        })
        {
            Assert.NotEqual(true, catalog.Get(entity)?.IsWritten);
            var adopt = Model(model)["adopt"]!;
            Assert.Equal((table, entity, true), (S(adopt["table"]!["name"]), S(adopt["entity"]), (bool)adopt["write"]!));   // the name of the log of changes stays
            Assert.Null(adopt["system"]!["is-active"]);   // the tables have no active column
        }
        Assert.Equal("Stock", S(Model("work.work-order-material")["fields"]!.AsArray().Single(f => S(f!["slug"]) == "supply-code")!["default"]));   // the default of the column stays
    }

    [Fact]
    public void The_rows_are_read_with_the_view_right_and_written_with_the_edit_right()
    {
        foreach (var model in Models)
            Assert.Equal([View], Model(model)["rowAccess"]!["rules"]!.AsArray().Select(r => S(r!["permission"])).OfType<string>());   // the administrator and the readers of work orders
        foreach (var source in new[] { "work-order-tasks", "work-order-skills" })
            Assert.Equal((View, View), (S(Source(source)["permission"]), S(Source(source)["parameters"]!["permission"])));

        string[] actions = ["work-order-complete-task", "work-order-reopen-task", "work-order-add-required-skill", "work-order-add-required-material", "work-order-remove-required-skill", "work-order-remove-required-material"];
        foreach (var action in actions)
        {
            Assert.Equal(Edit, S(ShippedDefinitions.Payload("action", action)["permission"]));
            foreach (var step in Steps(action).Where(s => Models.Contains(S(s["parameters"]!["recordType"]))))
            {
                var parameters = (JsonObject)step["parameters"]!;
                // a new row has no row access: the gate of the model asks the right; a stored row is found under the right the step names
                if (S(step["handler"]) == "record.create") Assert.Equal(Edit, S(Model(S(parameters["recordType"])!)["gates"]![S(parameters["gate"])!]!["permission"]));
                else Assert.Equal(Edit, S(parameters["permission"]));
            }
        }
    }

    [Theory]
    [InlineData("work-order-tasks", "workOrderTaskId,workOrderId,taskNumber,number,isCompleted,completedBy,completedDate,title,description,canCheck,canComplete,canReopen")]
    [InlineData("work-order-skills", "requiredSkillId,workOrderId,skillId,skill,minimumProficiencyLevel,plannedHours,canRemove")]
    public void The_lists_keep_the_column_names_of_the_page(string key, string names)
    {
        var parameters = (JsonObject)Source(key)["parameters"]!;
        Assert.Empty(new RecordGridProvider(null!).ValidateParameters(parameters));
        var type = Type(S(parameters["recordType"])!);
        var fields = parameters["fields"]!.AsArray().Select(f => (string)f!).ToList();
        Assert.All(fields, f => Assert.NotNull(type.Field(f)));
        var given = fields.Concat(((JsonObject)parameters["as"]!).Select(a => a.Key)).Concat(((JsonObject)parameters["phase"]!["columns"]!).Select(c => c.Key))
            .Concat((parameters["computed"] as JsonArray ?? []).Select(c => (string)c!["name"]!)).ToHashSet();
        Assert.All(names.Split(','), n => Assert.Contains(n, given));
        Assert.Equal("param:workOrderId", S(parameters["where"]!["work-order"]));
    }

    [Fact]
    public void A_task_is_checked_off_with_who_and_when_and_reopened_without()
    {
        foreach (var (action, done, by, at) in new[] { ("work-order-complete-task", "literal:true", "literal:$user", "literal:$now"), ("work-order-reopen-task", "literal:false", "literal:", "literal:") })
        {
            var step = Steps(action).Single(s => S(s["handler"]) == "record.update");
            var parameters = (JsonObject)step["parameters"]!;
            Assert.Empty(new RecordUpdateAction(null!).ValidateParameters(parameters));
            Assert.Equal((done, by, at), (S(step["values"]!["done"]), S(step["values"]!["by"]), S(step["values"]!["at"])));
            Assert.Equal(["is-completed", "completed-by", "completed-at"], ((JsonObject)parameters["map"]!).Select(m => (string)m.Value!));
            // a task of another order is refused, whatever the form posts
            Assert.NotNull(EntityJson.Denied(parameters["deny"], new Dictionary<string, object?> { ["work-order"] = 7 }, new Dictionary<string, string?> { ["workOrderId"] = "8" }, "sara", []));
            Assert.Null(EntityJson.Denied(parameters["deny"], new Dictionary<string, object?> { ["work-order"] = 7 }, new Dictionary<string, string?> { ["workOrderId"] = "7" }, "sara", []));
        }
        var type = Type("work.order-task");
        Assert.Equal("sara", RecordValues.Convert(type.Field("completed-by")!, "$user", "sara"));
        Assert.IsType<DateTime>(RecordValues.Convert(type.Field("completed-at")!, "$now", "sara"));
        Assert.Null(RecordValues.Convert(type.Field("completed-at")!, "", "sara"));
    }

    [Theory]
    [InlineData("work-order-remove-required-skill", "text:SkillId={was.skill}; Level={was.minimum-level}; PlannedHours={was.planned-hours}")]
    [InlineData("work-order-remove-required-material", "text:MaterialItemId={was.material-item}; RequiredQuantity={was.required-quantity}")]
    public void A_removed_row_belongs_to_the_order_and_its_values_go_to_the_log(string action, string before)
    {
        var steps = Steps(action);
        var (read, delete, record) = (steps[^3], steps[^2], steps[^1]);
        Assert.Equal(("record.read", "record.delete", "record.create"), (S(read["handler"]), S(delete["handler"]), S(record["handler"])));
        Assert.Empty(new RecordReadAction(null!).ValidateParameters((JsonObject)read["parameters"]!));
        Assert.Empty(new RecordDeleteAction(null!).ValidateParameters((JsonObject)delete["parameters"]!));
        Assert.Equal(S(read["values"]!["id"]), S(delete["values"]!["id"]));
        Assert.Equal("field:workOrderId", S(delete["values"]!["workOrderId"]));
        Assert.NotNull(EntityJson.Denied(delete["parameters"]!["deny"], new Dictionary<string, object?> { ["work-order"] = 7 }, new Dictionary<string, string?> { ["workOrderId"] = "8", ["supplied"] = "false" }, "sara", []));
        Assert.Null(EntityJson.Denied(delete["parameters"]!["deny"], new Dictionary<string, object?> { ["work-order"] = 7 }, new Dictionary<string, string?> { ["workOrderId"] = "7", ["supplied"] = "false" }, "sara", []));

        Assert.Equal(before, S(record["values"]!["before"]));
        var type = Type(S(read["parameters"]!["recordType"])!);
        foreach (var (name, value) in (JsonObject)record["values"]!)
            if (S(value) is { } text && text.StartsWith("step:was.", StringComparison.Ordinal)) { Assert.Contains("{" + name + "}", before); Assert.NotNull(type.Field(text["step:was.".Length..])); }
    }

    [Theory]
    [InlineData("work-order-add-required-skill", "work.order-skill", "skill")]
    [InlineData("work-order-add-required-material", "work.work-order-material", "material-item")]
    public void A_skill_or_a_material_is_added_once_to_an_order(string action, string model, string field)
    {
        var parameters = (JsonObject)Steps(action).Single(s => S(s["handler"]) == "record.create")["parameters"]!;
        Assert.Empty(new RecordCreateAction(null!).ValidateParameters(parameters));
        Assert.Equal(model, S(parameters["recordType"]));
        var rule = Assert.Single(ShippedDefinitions.Payload("model", model)["unique"]!.AsArray())!;
        Assert.Equal(S(rule["set"]), S(parameters["rules"]));   // the form asks the rule; an order made from a job plan takes the rows of the plan as they are
        Assert.Equal(["work-order", field], rule["fields"]!.AsArray().Select(f => (string)f!));
        Assert.NotNull(rule["message"]!["fa"]);
        Assert.All(new[] { "work-order", field }, f => Assert.True(Type(model).Field(f)!.Required));
    }
}
