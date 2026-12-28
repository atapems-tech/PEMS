using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1): light spec tests of the two engine parts the crews needed (a grid count list of composed texts, the phase as steps) and of the shipped models
/// organization.crew and organization.crew-member that replace CrewService, its interface and the five CrewAdmin operations. No database.
/// </summary>
public sealed class OrganizationCrewShippedTests
{
    private static JsonObject Json(string text) => JsonNode.Parse(text)!.AsObject();

    private static JsonArray Steps(string action) => ShippedDefinitions.Payload("action", action)["parameters"]!["steps"]!.AsArray();

    private static string[] Handlers(string action) => Steps(action).Select(s => s!["handler"]!.GetValue<string>()).ToArray();

    private static List<DefinitionFieldError> Checked(string counts)
    {
        var errors = new List<DefinitionFieldError>();
        RecordReadColumns.Check(Json("{ \"counts\": [ " + counts + " ] }"), [], errors);
        return errors;
    }

    [Fact]
    public void A_list_count_takes_a_text_of_placeholders_instead_of_a_field()
    {
        Assert.Empty(Checked("""{ "name": "people", "recordType": "shop.line", "parent": "order", "measure": "list", "text": "{buyer.first-name} ({kind})", "separator": "; ", "order": "line-no" }"""));
        Assert.Empty(Checked("""{ "name": "ids", "recordType": "shop.line", "parent": "order", "measure": "list", "field": "kind" }"""));   // the plain list, as before

        Assert.Contains(Checked("""{ "name": "people", "recordType": "shop.line", "parent": "order", "measure": "list", "text": "{kind}", "field": "kind" }"""), e => e.Pointer.EndsWith("/field"));
        Assert.Contains(Checked("""{ "name": "people", "recordType": "shop.line", "parent": "order", "measure": "list", "text": "no placeholder" }"""), e => e.Pointer.EndsWith("/text"));
        Assert.Contains(Checked("""{ "name": "people", "recordType": "shop.line", "parent": "order", "measure": "list", "text": "{kind} {" }"""), e => e.Pointer.EndsWith("/text"));
        Assert.Contains(Checked("""{ "name": "people", "recordType": "shop.line", "parent": "order", "measure": "list", "text": "{kind}", "separator": "" }"""), e => e.Pointer.EndsWith("/separator"));
        Assert.Contains(Checked("""{ "name": "people", "recordType": "shop.line", "parent": "order", "text": "{kind}" }"""), e => e.Pointer.EndsWith("/text"));   // only a list has a text
    }

    [Fact]
    public void The_text_of_a_child_row_is_its_columns_between_the_fixed_parts_trimmed()
    {
        var type = ModelRecords.Parse("shop", "line", """{ "fields": [ { "slug": "kind", "type": "text", "title": { "fa": "نوع", "en": "Kind" } }, { "slug": "line-no", "type": "number", "title": { "fa": "ردیف", "en": "No" } } ] }""");
        var parameters = new List<object?>();
        string Param(object? value) { parameters.Add(value); return "@p" + (parameters.Count - 1); }

        var sql = RecordListTexts.Sql(type, "{line-no}: {kind}!", Param);

        Assert.Equal("LTRIM(RTRIM(CONCAT(N'', COALESCE(CONVERT(nvarchar(400), [line-no]), N''), @p0, COALESCE(CONVERT(nvarchar(400), [kind]), N''), @p1)))", sql);
        Assert.Equal(new object?[] { ": ", "!" }, parameters);
        Assert.Null(RecordListTexts.Unknown(type, "{line-no} {kind}"));
        Assert.Equal("{nope}", RecordListTexts.Unknown(type, "{kind} {nope}"));
        Assert.Equal("{kind.name}", RecordListTexts.Unknown(type, "{kind.name}"));   // a field is of the model a lookup points to; kind is no lookup
    }

    [Fact]
    public void The_phase_steps_name_a_part_and_an_action_and_pass_a_record_without_an_owner_only_when_optional()
    {
        var check = new PhaseCheckStep(null!);
        var record = new PhaseRecordStep(null!);

        Assert.Empty(check.ValidateParameters(Json("""{ "recordType": "work.work-order", "part": "Crew", "action": "Add", "optional": true }""")));
        Assert.Empty(record.ValidateParameters(Json("""{ "recordType": "work.work-order", "part": "Crew", "action": "Remove", "audit": "Active=false", "before": "Id={id}" }""")));
        Assert.NotEmpty(check.ValidateParameters(Json("""{ "recordType": "work.work-order", "part": "Crew", "action": "Paint" }""")));
        Assert.NotEmpty(check.ValidateParameters(Json("""{ "recordType": "work.work-order", "part": "Crew", "action": "Add", "audit": "x" }""")));   // the check writes no line

        var none = new Dictionary<string, string?> { ["recordId"] = "" };
        var owned = new Dictionary<string, string?> { ["recordId"] = "12" };
        var optional = Json("""{ "recordType": "work.work-order", "part": "Crew", "action": "Add", "optional": true }""");
        Assert.True(PhaseGuardStep.Skips(optional, none));
        Assert.False(PhaseGuardStep.Skips(optional, owned));
        Assert.False(PhaseGuardStep.Skips(Json("""{ "recordType": "work.work-order", "part": "Crew", "action": "Add" }"""), none));
    }

    [Fact]
    public void The_two_models_adopt_the_crew_tables_and_show_their_rows_to_the_crew_permissions()
    {
        var crew = ShippedDefinitions.Payload("model", "organization.crew");
        var member = ShippedDefinitions.Payload("model", "organization.crew-member");

        // the payload reads flat here (storage.adopt -> adopt, access.rowAccess -> rowAccess), as the stored head document
        Assert.Equal("Crews", crew["adopt"]!["table"]!["name"]!.GetValue<string>());
        Assert.Equal("CrewMembers", member["adopt"]!["table"]!["name"]!.GetValue<string>());
        Assert.True(crew["adopt"]!["write"]!.GetValue<bool>() && member["adopt"]!["write"]!.GetValue<bool>());
        Assert.Equal("none", crew["rowAccess"]!["default"]!.GetValue<string>());
        Assert.Equal(new[] { "Crew.View", "Crew.Create", "Crew.Edit" }, crew["rowAccess"]!["rules"]!.AsArray().Select(r => r!["permission"]!.GetValue<string>()));
        Assert.Equal(new[] { "Crew.View", "Crew.Edit" }, member["rowAccess"]!["rules"]!.AsArray().Select(r => r!["permission"]!.GetValue<string>()));
        Assert.Equal("organization.crew", member["fields"]!.AsArray().Single(f => f!["slug"]!.GetValue<string>() == "crew")!["target"]!.GetValue<string>());
        Assert.NotNull(ModelRecords.Parse("organization", "crew-member", member.ToJsonString()).Field("joined-date"));
    }

    [Theory]
    [InlineData("crew-create", "Crew.Create")]
    [InlineData("crew-add-member", "Crew.Edit")]
    [InlineData("crew-remove-member", "Crew.Edit")]
    [InlineData("work-order-create-crew", "WorkOrder.Edit")]
    public void Each_crew_write_keeps_the_permission_of_its_operation_and_runs_outside_one_transaction_so_the_guard_keeps_its_lines(string action, string permission)
    {
        var payload = ShippedDefinitions.Payload("action", action);

        Assert.Equal("action.steps", payload["handler"]!.GetValue<string>());
        Assert.Equal(permission, payload["permission"]!.GetValue<string>());
        Assert.False(payload["parameters"]!["transaction"]!.GetValue<bool>());
        var handlers = Handlers(action);
        Assert.True(Array.IndexOf(handlers, "phase.check") < Array.FindIndex(handlers, h => h is "record.create" or "record.save" or "record.update-where"), action);   // the guard decides before any write
        Assert.Equal("phase.record", handlers[^1]);
    }

    [Fact]
    public void A_member_is_one_row_per_crew_and_person_refused_while_active_and_joined_again_otherwise()
    {
        Assert.Equal(new[] { "record.read", "phase.check", "record.save", "record.update-where", "phase.record" }, Handlers("crew-add-member"));
        var save = Steps("crew-add-member")[2]!;
        Assert.Equal(new[] { "crew", "employee" }, save["parameters"]!["key"]!.AsArray().Select(k => k!.GetValue<string>()));
        Assert.Equal("update", save["parameters"]!["onExisting"]!.GetValue<string>());
        Assert.Equal(new[] { "values.crewActive == 'false'" }, save["parameters"]!["deny"]!.AsArray().Select(d => d!["when"]!.GetValue<string>()));
        OrganizationEmployeeShippedTests.OnePerActive("organization.crew-member", "crew", "employee");
        var joined = Steps("crew-add-member")[3]!["parameters"]!["set"]!;
        Assert.Equal("now()", joined["joined-date"]!.GetValue<string>());
        Assert.Equal("null", joined["left-date"]!.GetValue<string>());
        Assert.Empty(new RecordUpdateWhereAction(null!).ValidateParameters(Steps("crew-add-member")[3]!["parameters"]!.AsObject()));

        // leaving ends the row: switched off with the left date, never deleted
        var left = Steps("crew-remove-member").Single(s => s!["handler"]!.GetValue<string>() == "record.update-where")!["parameters"]!;
        Assert.Equal("false", left["set"]!["is-active"]!.GetValue<string>());
        Assert.Equal("now()", left["set"]!["left-date"]!.GetValue<string>());
        Assert.Empty(new RecordUpdateWhereAction(null!).ValidateParameters(left.AsObject()));

        // a person who is gone or switched off joins no crew: the model's own rules, on the new row and on the row that is switched on again
        var rules = ShippedDefinitions.Payload("model", "organization.crew-member")["rules"]!.AsArray();
        Assert.Equal(4, rules.Count);
        Assert.All(rules, r => Assert.Equal("organization.employee", r!["counts"]!.AsObject().Single().Value!["recordType"]!.GetValue<string>()));
    }

    [Fact]
    public void The_crew_page_reads_its_two_lists_as_records_and_no_crew_operation_is_left()
    {
        foreach (var source in new[] { "crew-list", "crew-members" })
        {
            var payload = ShippedDefinitions.Payload("data-source", source);
            Assert.Equal("record", payload["provider"]!.GetValue<string>());
            Assert.Equal("Crew.View", payload["permission"]!.GetValue<string>());
            Assert.True(payload["parameters"]!["where"]!["is-active"]!.GetValue<bool>());
        }
        var counts = ShippedDefinitions.Payload("data-source", "crew-list")["parameters"]!["counts"]!.AsArray();
        Assert.Equal(new[] { "memberCount", "members" }, counts.Select(c => c!["name"]!.GetValue<string>()));
        Assert.Equal("{employee.first-name} {employee.last-name} ({role.name})", counts[1]!["text"]!.GetValue<string>());
        var errors = new List<DefinitionFieldError>();
        RecordReadColumns.Check(ShippedDefinitions.Payload("data-source", "crew-list")["parameters"]!.AsObject(), ["code", "name", "work-order", "workOrderNumber"], errors);
        Assert.Empty(errors);

        var text = ShippedDefinitions.Text("page", "crews");
        Assert.DoesNotContain("operation", text);
        var catalog = OperationCatalog.Scan(typeof(PEMS.Application.Common.PemsOperationAttribute).Assembly);
        Assert.Null(catalog.Get("CrewAdmin", "Crews"));
        Assert.Null(catalog.Get("Crew", "Create"));
    }
}
