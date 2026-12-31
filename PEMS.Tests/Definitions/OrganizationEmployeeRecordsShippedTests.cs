using System.Text.Json.Nodes;
using PEMS.Application.Expressions;
using PEMS.Tests.TestSupport;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250: the step record.update-where, and the skills, qualifications, certifications and labor rates of an employee: who reads and changes them, a new rate and the expiry. No database.
/// </summary>
public sealed class OrganizationEmployeeRecordsShippedTests
{
    private static readonly string[] Models = ["employee-skill", "employee-qualification", "employee-certification", "employee-labor-rate"];

    private static readonly string[] Actions = ["employee-skill-add", "employee-skill-remove", "employee-qualification-add", "employee-qualification-remove", "employee-certification-add", "employee-certification-remove", "employee-labor-rate"];

    private static RecordModel Type(string model) => ModelRecords.Parse("organization", model, ShippedDefinitions.Payload("model", "organization." + model).ToJsonString());

    private static JsonArray Steps(string action) => ShippedDefinitions.Payload("action", action)["parameters"]!["steps"]!.AsArray();

    [Fact]
    public void Update_where_asks_for_a_where_and_a_set_of_expressions_and_returns_the_count()
    {
        var handler = new RecordUpdateWhereAction(null!);

        Assert.Equal(new[] { "count" }, handler.ReturnedKeys(null));
        Assert.Empty(handler.ValidateParameters(JsonNode.Parse("""{ "model": "shop.price", "where": { "owner": "param:ownerId", "valid-to": null }, "set": { "valid-to": "addDays(values.from, -1)" }, "first": { "order": "valid-from", "desc": true } }""")!.AsObject()));
        var errors = handler.ValidateParameters(JsonNode.Parse("""{ "model": "shop.price", "set": { "valid-to": "addDays(values.from" }, "first": { "by": "x" }, "other": 1 }""")!.AsObject());
        Assert.Contains(errors, e => e.Pointer == "/where");            // never every row
        Assert.Contains(errors, e => e.Pointer == "/set/valid-to");     // an expression that does not compile
        Assert.Contains(errors, e => e.Pointer == "/first");
        Assert.Contains(errors, e => e.Pointer == "/other");
        Assert.Contains(handler.ValidateParameters(JsonNode.Parse("""{ "model": "shop.price", "where": { "owner": 1 } }""")!.AsObject()), e => e.Pointer == "/set");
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
        Assert.Equal(RecordSql.Column(type, "id"), all.Order);
        var (top, order) = RecordUpdateWhereAction.FirstOrder(type, JsonNode.Parse("""{ "first": { "order": "valid-from", "desc": true } }""")!.AsObject());
        Assert.Equal("TOP (1) ", top);
        Assert.StartsWith("[valid-from] DESC, ", order);
    }

    [Fact]
    public void The_records_of_an_employee_are_read_and_changed_only_by_the_administrator_and_the_engineering_manager()
    {
        foreach (var model in Models)
        {
            var payload = ShippedDefinitions.Payload("model", "organization." + model);
            Assert.True(payload["adopt"]!["write"]!.GetValue<bool>());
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
    public void A_new_labor_rate_closes_the_open_rate_of_its_type_the_day_before_and_refuses_a_negative_rate()
    {
        var steps = Steps("employee-labor-rate");
        var close = steps[0]!["parameters"]!.AsObject();
        var where = close["where"]!.AsObject();

        Assert.Equal(("param:employeeId", "param:rateType"), ((string?)where["employee"], (string?)where["rate-type"]));
        Assert.True(where.ContainsKey("effective-to"));
        Assert.Null(where["effective-to"]);   // only the open rate is closed
        var (changes, problem) = RecordUpdateWhereAction.Changes(Type("employee-labor-rate"), close["set"]!.AsObject(), new Dictionary<string, string?> { ["effectiveFrom"] = "2026-03-10" }, new Dictionary<string, object?> { ["effective-to"] = null }, "sara");
        Assert.Null(problem);
        Assert.Equal(new DateTime(2026, 3, 9), Convert.ToDateTime(Assert.Single(changes!).Value));

        TranslatableText? Refused(string from) => RecordRowFind.Refused(close, new Dictionary<string, object?> { ["effectiveFrom"] = from },
            new Dictionary<string, object?> { ["effective-from"] = new DateTime(2026, 3, 10) }, new Dictionary<string, object?>(), DateTime.Now);
        Assert.Null(Refused("2026-03-11"));
        Assert.NotNull(Refused("2026-03-10"));   // the open rate would end before it starts
        Assert.NotNull(Refused("2026-02-01"));

        Assert.Equal("number(values.rate) < 0", steps[1]!["parameters"]!["deny"]![1]!["when"]!.GetValue<string>());
        Assert.NotNull(Type("employee-labor-rate").Field("employee")!.MustExist);
    }

    [Theory]
    [InlineData(null, "Unknown")]
    [InlineData("2026-03-09T00:00:00", "Overdue")]
    [InlineData("2026-03-10T00:00:00", "Due soon")]
    [InlineData("2026-04-09T00:00:00", "Due soon")]
    [InlineData("2026-04-10T00:00:00", "OK")]
    public void A_qualification_and_a_certification_are_due_soon_within_thirty_days_of_their_expiry(string? expiry, string state)
    {
        foreach (var source in new[] { "employee-qualifications", "employee-certifications" })
        {
            var parameters = ShippedDefinitions.Payload("data-source", source)["parameters"]!;
            var expression = parameters["computed"]!.AsArray().Single(c => c!["name"]!.GetValue<string>() == "expiry")!["expression"]!.GetValue<string>();
            var context = new ExpressionContext(new Dictionary<string, object?> { ["row"] = new Dictionary<string, object?> { ["expiry-date"] = expiry } }, new DateTime(2026, 3, 10, 14, 0, 0));

            Assert.Equal(state, ExpressionCompiler.Compile(expression, ["row"]).Evaluate(context));
        }
    }
}
