using System.Text.Json.Nodes;
using PEMS.Application.Expressions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1): light spec tests of the step record.update-where and of the shipped models that replace the deleted employee skill and labor rate services and the eleven
/// Employee operations over skills, qualifications, certifications and labor rates. No database.
/// </summary>
public sealed class OrganizationEmployeeRecordsShippedTests
{
    private static readonly string[] Models = ["employee-skill", "employee-qualification", "employee-certification", "employee-labor-rate"];

    private static readonly string[] Actions = ["employee-skill-add", "employee-skill-remove", "employee-qualification-add", "employee-qualification-remove", "employee-certification-add", "employee-certification-remove", "employee-labor-rate"];

    private static RecordType Type(string model) => ModelRecords.Parse("organization", model, ShippedDefinitions.Payload("model", "organization." + model).ToJsonString());

    private static JsonArray Steps(string action) => ShippedDefinitions.Payload("action", action)["parameters"]!["steps"]!.AsArray();

    [Fact]
    public void Update_where_asks_for_a_where_and_a_set_of_expressions_and_returns_the_count()
    {
        var handler = new RecordUpdateWhereAction(null!);

        Assert.Equal(new[] { "count" }, handler.ReturnedKeys(null));
        Assert.Empty(handler.ValidateParameters(JsonNode.Parse("""{ "recordType": "shop.price", "where": { "owner": "param:ownerId", "valid-to": null }, "set": { "valid-to": "addDays(values.from, -1)" }, "first": { "order": "valid-from", "desc": true } }""")!.AsObject()));
        var errors = handler.ValidateParameters(JsonNode.Parse("""{ "recordType": "shop.price", "set": { "valid-to": "addDays(values.from" }, "first": { "by": "x" }, "other": 1 }""")!.AsObject());
        Assert.Contains(errors, e => e.Pointer == "/where");            // never every row
        Assert.Contains(errors, e => e.Pointer == "/set/valid-to");     // an expression that does not compile
        Assert.Contains(errors, e => e.Pointer == "/first");
        Assert.Contains(errors, e => e.Pointer == "/other");
        Assert.Contains(handler.ValidateParameters(JsonNode.Parse("""{ "recordType": "shop.price", "where": { "owner": 1 } }""")!.AsObject()), e => e.Pointer == "/set");
    }

    [Fact]
    public void Update_where_works_out_the_changes_of_a_row_from_the_step_values_and_the_row()
    {
        var type = Type("employee-labor-rate");
        var set = JsonNode.Parse("""{ "effective-to": "addDays(values.effectiveFrom, -1)", "currency": "row.currency == 'IRR' ? 'EUR' : row.currency" }""")!.AsObject();
        var row = new Dictionary<string, object?> { ["currency"] = "IRR", ["effective-to"] = null };

        var (changes, problem) = RecordUpdateWhereAction.Changes(type, set, new Dictionary<string, string?> { ["effectiveFrom"] = "2026-03-10" }, row, "sara");

        Assert.Null(problem);
        Assert.Equal(new DateTime(2026, 3, 9), Convert.ToDateTime(changes!["effective-to"]));
        Assert.Equal("EUR", changes["currency"]);
        Assert.NotNull(RecordUpdateWhereAction.Changes(type, JsonNode.Parse("""{ "no-such-field": "1" }""")!.AsObject(), new Dictionary<string, string?>(), row, "sara").Problem);
        Assert.NotNull(RecordUpdateWhereAction.Changes(type, JsonNode.Parse("""{ "effective-to": "'not a date'" }""")!.AsObject(), new Dictionary<string, string?>(), row, "sara").Problem);
    }

    [Fact]
    public void Update_where_reads_every_row_by_id_or_the_first_in_an_order()
    {
        var type = ModelRecords.Parse("shop", "price", """{ "fields": [ { "slug": "valid-from", "type": "date", "title": { "fa": "از", "en": "From" } } ] }""");

        var all = RecordUpdateWhereAction.FirstOrder(type, []);
        Assert.Equal("", all.Top);
        Assert.Equal(RecordSql.Sys(type, "id"), all.Order);
        var (top, order) = RecordUpdateWhereAction.FirstOrder(type, JsonNode.Parse("""{ "first": { "order": "valid-from", "desc": true } }""")!.AsObject());
        Assert.Equal("TOP (1) ", top);
        Assert.StartsWith("[valid-from] DESC, ", order);
    }

    [Fact]
    public void The_four_models_adopt_their_tables_and_are_read_and_changed_only_by_the_two_roles_of_the_operations()
    {
        foreach (var model in Models)
        {
            var payload = ShippedDefinitions.Payload("model", "organization." + model);
            var type = Type(model);

            // the payload reads flat here (storage.adopt -> adopt, access.rowAccess -> rowAccess), as the stored head document
            Assert.True(payload["adopt"]!["write"]!.GetValue<bool>());
            Assert.NotNull(type.Field("employee"));
            Assert.Equal("none", payload["rowAccess"]!["default"]!.GetValue<string>());
            Assert.Equal(new[] { "SystemAdmin", "EngineeringManager" }, payload["rowAccess"]!["rules"]![0]!["roles"]!.AsArray().Select(r => r!.GetValue<string>()));
        }
        // a create has no row for the row access to hide, so every write step carries the role rule itself
        foreach (var key in Actions)
        {
            var writes = Steps(key).Where(s => s!["handler"]!.GetValue<string>() is "record.create" or "record.save" or "record.update").ToList();
            Assert.True(writes.Count == 1, key);
            Assert.Contains("'EngineeringManager' in user.roles", writes[0]!["parameters"]!["deny"]![0]!["when"]!.GetValue<string>());
        }
    }

    [Fact]
    public void A_skill_is_one_row_per_employee_and_skill_refused_while_active_and_switched_on_again_otherwise()
    {
        var steps = Steps("employee-skill-add");
        var save = steps[1]!["parameters"]!.AsObject();

        Assert.Equal("record.measure", steps[0]!["handler"]!.GetValue<string>());
        Assert.True(steps[0]!["parameters"]!["measures"]![0]!["where"]!["is-active"]!.GetValue<bool>());
        Assert.Equal("record.save", steps[1]!["handler"]!.GetValue<string>());
        Assert.Equal(new[] { "employee", "skill" }, save["key"]!.AsArray().Select(k => k!.GetValue<string>()));
        Assert.Equal("update", save["onExisting"]!.GetValue<string>());
        Assert.Equal("is-active", save["map"]!["isActive"]!.GetValue<string>());
        Assert.Equal("literal:true", steps[1]!["values"]!["isActive"]!.GetValue<string>());
        Assert.Equal("step:m.active", steps[1]!["values"]!["active"]!.GetValue<string>());
        Assert.Equal("number(values.active) > 0", save["deny"]![1]!["when"]!.GetValue<string>());
        Assert.Empty(new RecordSaveAction(null!).ValidateParameters(save));
        Assert.Equal("literal:false", Steps("employee-skill-remove")[0]!["values"]!["isActive"]!.GetValue<string>());
    }

    [Fact]
    public void A_new_labor_rate_closes_the_open_rate_of_its_type_the_day_before_and_refuses_a_negative_rate()
    {
        var steps = Steps("employee-labor-rate");
        var close = steps[0]!["parameters"]!.AsObject();

        Assert.Equal(RecordUpdateWhereAction.HandlerKey, steps[0]!["handler"]!.GetValue<string>());
        Assert.Empty(new RecordUpdateWhereAction(null!).ValidateParameters(close));
        Assert.Equal("param:employeeId", close["where"]!["employee"]!.GetValue<string>());
        Assert.Equal("param:rateType", close["where"]!["rate-type"]!.GetValue<string>());
        Assert.True(close["where"]!.AsObject().ContainsKey("effective-to"));
        Assert.Null(close["where"]!["effective-to"]);
        Assert.Equal("addDays(values.effectiveFrom, -1)", close["set"]!["effective-to"]!.GetValue<string>());
        Assert.Equal("record.create", steps[1]!["handler"]!.GetValue<string>());
        Assert.Equal("number(values.rate) < 0", steps[1]!["parameters"]!["deny"]![1]!["when"]!.GetValue<string>());
        Assert.NotNull(Type("employee-labor-rate").Field("employee")!.MustExist);
    }

    [Theory]
    [InlineData(null, "Unknown")]
    [InlineData("2026-03-09T00:00:00", "Overdue")]
    [InlineData("2026-03-10T00:00:00", "Due soon")]
    [InlineData("2026-04-09T00:00:00", "Due soon")]
    [InlineData("2026-04-10T00:00:00", "OK")]
    public void The_expiry_state_of_a_qualification_and_a_certification_is_the_one_the_operation_showed(string? expiry, string state)
    {
        foreach (var source in new[] { "employee-qualifications", "employee-certifications" })
        {
            var parameters = ShippedDefinitions.Payload("data-source", source)["parameters"]!;
            var expression = parameters["computed"]!.AsArray().Single(c => c!["name"]!.GetValue<string>() == "expiry")!["expression"]!.GetValue<string>();
            var context = new ExpressionContext(new Dictionary<string, object?> { ["row"] = new Dictionary<string, object?> { ["expiry-date"] = expiry } }, new DateTime(2026, 3, 10, 14, 0, 0));

            Assert.Equal(state, ExpressionCompiler.Compile(expression, ["row"]).Evaluate(context));
            Assert.Equal("param:id", parameters["where"]!["employee"]!.GetValue<string>());
            Assert.True(parameters["where"]!["is-active"]!.GetValue<bool>());
        }
    }

    [Fact]
    public void The_employee_page_reads_and_writes_these_records_through_no_operation()
    {
        var text = ShippedDefinitions.Text("page", "employee-details");

        foreach (var gone in new[] { "AddSkill", "RemoveSkill", "AddQualification", "RemoveQualification", "AddCertification", "RemoveCertification", "SetLaborRate", "LaborRates", "\"Skills\"", "\"Qualifications\"", "\"Certifications\"" })
            Assert.DoesNotContain(gone, text);
        foreach (var source in new[] { "employee-skills", "employee-qualifications", "employee-certifications", "employee-labor-rates" })
            Assert.Equal("record", ShippedDefinitions.Payload("data-source", source)["provider"]!.GetValue<string>());
        Assert.False(ShippedDefinitions.Payload("data-source", "employee-labor-rates")["parameters"]!["where"]!.AsObject().ContainsKey("is-active"));   // the history shows closed and switched-off rates too
    }
}
