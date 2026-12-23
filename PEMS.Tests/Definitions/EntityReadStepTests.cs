using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1): <c>entity.read</c>, the step that loads one row of a registered entity for the steps after it (by the posted id, or by a match with an optional answer), with
/// composed texts and deny rules over the row; and the shipped action that raises a work request from a finding with it (what FindingFunctions.RaiseWorkRequestAsync did).
/// </summary>
public sealed class EntityReadStepTests
{
    private sealed class Access(bool allow) : IDefinitionAccess
    {
        public List<string?> Asked { get; } = [];
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) { Asked.Add(permission); return Task.FromResult(allow); }
    }

    private static readonly EntityCatalog Catalog = new EntityCatalog()
        .Add<Finding>("FindingId", e => e.Read("CMFinding.View").Readable("EquipmentId", "ObservedAt", "Description", "Condition", "WorkRequestId", "Status"))
        .Add<ConditionPriorityMapping>("ConditionPriorityMappingId", e => e.Read("MaintenanceMasterData.View").Readable("Condition", "Priority", "IsActive"));

    private static (EntityReadAction Read, string Db, Access Access) Setup(bool allow = true)
    {
        var db = "entity-read-" + Guid.NewGuid();
        var access = new Access(allow);
        var sp = new ServiceCollection().AddScoped(_ => PemsDbContextFactory.CreateInMemory(db)).AddSingleton<IDefinitionAccess>(access).BuildServiceProvider();
        return (new EntityReadAction(sp.GetRequiredService<IServiceScopeFactory>(), Catalog), db, access);
    }

    private static ActionInvocation Invocation(string parameters, params (string, string?)[] values)
        => new(values.ToDictionary(v => v.Item1, v => v.Item2, StringComparer.Ordinal), "en", ["Planner"], "hamid", (JsonObject)JsonNode.Parse(parameters)!);

    private static async Task<int> FindingAsync(string db, int? workRequestId = null)
    {
        using var seed = PemsDbContextFactory.CreateInMemory(db);
        var finding = new Finding { EquipmentId = 7, ObservedAt = new DateTime(2026, 3, 9, 14, 30, 0), Description = "Bearing noise", Condition = "Alert", WorkRequestId = workRequestId };
        seed.Findings.Add(finding);
        await seed.SaveChangesAsync();
        return finding.FindingId;
    }

    private const string ReadFinding = """
        { "entity": "Finding", "permission": "WorkRequest.Create",
          "deny": [ { "when": "row.WorkRequestId != null", "message": { "fa": "متصل است", "en": "Already linked." } },
                    { "when": "isEmpty(values.employeeId)", "message": { "fa": "کارمند نیست", "en": "No employee." } } ],
          "texts": { "title": "Finding - {Condition} - Equipment #{EquipmentId}", "reported": "({Condition}) {ObservedAt:yyyy-MM-dd}: {Description}", "source": "Finding#{id}" } }
        """;

    [Fact]
    public async Task The_row_of_the_posted_id_is_returned_with_its_readable_properties_the_key_and_the_composed_texts()
    {
        var (read, db, access) = Setup();
        var id = await FindingAsync(db);
        Assert.Empty(read.ValidateParameters((JsonObject)JsonNode.Parse(ReadFinding)!));
        var saved = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            var outcome = await read.ExecuteAsync(Invocation(ReadFinding, ("id", id.ToString(CultureInfo.InvariantCulture)), ("employeeId", "3")), default);
            Assert.True(outcome.Ok, outcome.FormError?.ToString());
            var returned = outcome.Returned!;
            Assert.Equal(id.ToString(CultureInfo.InvariantCulture), returned["id"]);
            Assert.Equal("7", returned["EquipmentId"]);
            Assert.Equal("Alert", returned["Condition"]);
            Assert.Null(returned["WorkRequestId"]);
            Assert.Equal("Finding - Alert - Equipment #7", returned["title"]);
            Assert.Equal("(Alert) 2026-03-09: Bearing noise", returned["reported"]);
            Assert.Equal("Finding#" + id.ToString(CultureInfo.InvariantCulture), returned["source"]);
        }
        finally { CultureInfo.CurrentCulture = saved; }
        Assert.Equal(["WorkRequest.Create"], access.Asked);   // the named permission is the read right of the step, not the entity's own
    }

    [Fact]
    public async Task A_deny_rule_over_the_row_or_the_step_values_refuses_with_its_message()
    {
        var (read, db, _) = Setup();
        var linked = await FindingAsync(db, workRequestId: 12);
        var refused = await read.ExecuteAsync(Invocation(ReadFinding, ("id", linked.ToString(CultureInfo.InvariantCulture)), ("employeeId", "3")), default);
        Assert.False(refused.Ok);
        Assert.Equal("Already linked.", refused.FormError!.Resolve(CultureInfo.GetCultureInfo("en")));

        var open = await FindingAsync(db);
        var noEmployee = await read.ExecuteAsync(Invocation(ReadFinding, ("id", open.ToString(CultureInfo.InvariantCulture)), ("employeeId", null)), default);
        Assert.Equal("No employee.", noEmployee.FormError!.Resolve(CultureInfo.GetCultureInfo("en")));
    }

    [Fact]
    public async Task No_row_refuses_and_a_user_without_the_right_is_refused_before_any_read()
    {
        var (read, db, _) = Setup();
        Assert.False((await read.ExecuteAsync(Invocation(ReadFinding, ("id", "999"), ("employeeId", "3")), default)).Ok);
        Assert.False((await read.ExecuteAsync(Invocation(ReadFinding, ("employeeId", "3")), default)).Ok);   // no id at all

        var (closed, closedDb, access) = Setup(allow: false);
        var id = await FindingAsync(closedDb);
        Assert.False((await closed.ExecuteAsync(Invocation(ReadFinding, ("id", id.ToString(CultureInfo.InvariantCulture)), ("employeeId", "3")), default)).Ok);
        Assert.False(await closed.MayAsync(Invocation(ReadFinding), default));
        Assert.False(await closed.MayAsync(Invocation("""{ "entity": "Finding" }"""), default));   // without a named permission the entity's own read decides
        Assert.Contains("CMFinding.View", access.Asked);
    }

    private const string ReadMapping = """
        { "entity": "ConditionPriorityMapping", "permission": "WorkRequest.Create", "match": { "Condition": "condition" }, "where": { "IsActive": true }, "optional": true, "defaults": { "Priority": "Medium" } }
        """;

    [Fact]
    public async Task An_optional_match_returns_the_first_fitting_row_or_its_defaults()
    {
        var (read, db, _) = Setup();
        Assert.Empty(read.ValidateParameters((JsonObject)JsonNode.Parse(ReadMapping)!));
        using (var seed = PemsDbContextFactory.CreateInMemory(db))
        {
            seed.ConditionPriorityMappings.Add(new ConditionPriorityMapping { Condition = "Alert", Priority = "Low", IsActive = false });
            seed.ConditionPriorityMappings.Add(new ConditionPriorityMapping { Condition = "Alert", Priority = "High", IsActive = true });
            await seed.SaveChangesAsync();
        }
        var found = await read.ExecuteAsync(Invocation(ReadMapping, ("condition", "Alert")), default);
        Assert.True(found.Ok);
        Assert.Equal("High", found.Returned!["Priority"]);   // the inactive row is outside the where

        var none = await read.ExecuteAsync(Invocation(ReadMapping, ("condition", "Normal")), default);
        Assert.True(none.Ok);
        Assert.Equal("Medium", none.Returned!["Priority"]);
        Assert.False(none.Returned.ContainsKey("id"));

        var strict = ReadMapping.Replace("\"optional\": true, \"defaults\": { \"Priority\": \"Medium\" }", "\"missing\": { \"fa\": \"نیست\", \"en\": \"No mapping.\" }", StringComparison.Ordinal);
        var refused = await read.ExecuteAsync(Invocation(strict, ("condition", "Normal")), default);
        Assert.Equal("No mapping.", refused.FormError!.Resolve(CultureInfo.GetCultureInfo("en")));
    }

    [Theory]
    [InlineData("""{ "entity": "Nope" }""")]
    [InlineData("""{ "entity": "Finding", "match": { "Location": "x" } }""")]                                   // not a readable property
    [InlineData("""{ "entity": "Finding", "where": { "Status": "Open" } }""")]                                  // where without match
    [InlineData("""{ "entity": "Finding", "match": { "Status": "s" }, "defaults": { "Status": "Open" } }""")]   // defaults without optional
    [InlineData("""{ "entity": "Finding", "texts": { "title": "{Nope}" } }""")]
    [InlineData("""{ "entity": "Finding", "texts": { "Status": "x" } }""")]                                     // a text may not hide a property
    [InlineData("""{ "entity": "Finding", "permission": "nope" }""")]
    [InlineData("""{ "entity": "Finding", "deny": [ { "when": "row.(" } ] }""")]
    [InlineData("""{ "entity": "Finding", "other": 1 }""")]
    public void A_wrong_parameter_is_refused_when_the_definition_is_loaded(string parameters)
        => Assert.NotEmpty(new EntityReadAction(null!, Catalog).ValidateParameters((JsonObject)JsonNode.Parse(parameters)!));

    // ---- the shipped action ----

    private static JsonArray ShippedSteps() => (JsonArray)ShippedDefinitions.Payload("action", "finding-raise-work-request")["parameters"]!["steps"]!;

    [Fact]
    public void Raising_a_work_request_from_a_finding_is_four_steps_under_the_old_permission()
    {
        var payload = ShippedDefinitions.Payload("action", "finding-raise-work-request");
        Assert.Equal("action.steps", (string?)payload["handler"]);
        Assert.Equal("WorkRequest.Create", (string?)payload["permission"]);
        var steps = ShippedSteps().Select(s => (JsonObject)s!).ToList();
        Assert.Equal(["entity.read", "entity.read", "record.create", "entity.update"], steps.Select(s => (string?)s["handler"]));

        var catalog = EntityCatalog.Default();
        var read = new EntityReadAction(null!, catalog);
        Assert.Empty(read.ValidateParameters((JsonObject)steps[0]["parameters"]!));
        Assert.Empty(read.ValidateParameters((JsonObject)steps[1]["parameters"]!));
        Assert.Empty(new EntityUpdateAction(null!, catalog).ValidateParameters((JsonObject)steps[3]["parameters"]!));

        // the finding: refused when it is linked already or the user has no employee; the texts the old function composed
        var finding = (JsonObject)steps[0]["parameters"]!;
        Assert.Equal("Finding", (string?)finding["entity"]);
        Assert.Equal(2, ((JsonArray)finding["deny"]!).Count);
        Assert.Equal("Finding - {Condition} - Equipment #{EquipmentId}", (string?)finding["texts"]!["title"]);
        Assert.Equal("Finding#{id}", (string?)finding["texts"]!["source"]);
        Assert.Equal("field:findingId", (string?)steps[0]["values"]!["id"]);

        // the priority: the active mapping of the finding's condition, Medium when none is configured
        var mapping = (JsonObject)steps[1]["parameters"]!;
        Assert.Equal("ConditionPriorityMapping", (string?)mapping["entity"]);
        Assert.True((bool)mapping["optional"]!);
        Assert.Equal("Medium", (string?)mapping["defaults"]!["Priority"]);
        Assert.Equal("step:f.Condition", (string?)steps[1]["values"]!["condition"]);

        // the work request: the model, with its source; then the finding is linked in the same transaction
        var create = (JsonObject)steps[2]["parameters"]!;
        Assert.Equal("work.work-request", (string?)create["recordType"]);
        var type = ModelRecords.Parse("work", "work-request", ShippedDefinitions.Payload("model", "work.work-request"));
        Assert.All(((JsonObject)create["map"]!).Select(m => (string?)m.Value), slug => Assert.NotNull(type.Field(slug!)));
        var values = (JsonObject)steps[2]["values"]!;
        Assert.Equal(((JsonObject)create["map"]!).Select(m => m.Key).Order(), values.Select(v => v.Key).Order());
        Assert.Equal("literal:Finding", (string?)values["sourceType"]);
        Assert.Equal("step:m.Priority", (string?)values["requestedPriority"]);
        Assert.Equal("context:employeeId", (string?)values["requestedBy"]);
        Assert.Equal("step:wr.id", (string?)steps[3]["values"]!["workRequestId"]);
        Assert.Equal("literal:Linked", (string?)steps[3]["values"]!["status"]);
        Assert.All(new[] { 0, 1, 3 }, i => Assert.Equal("WorkRequest.Create", (string?)steps[i]["parameters"]!["permission"]));
    }
    // SCRUM-1250 (ERP round 1, e07): "filter", the conditions equality cannot say (an operator, a value of a related row), in the grammar of a grid's fixed where
    private static readonly EntityCatalog Lines = new EntityCatalog()
        .Add<StoreRequisition>("StoreRequisitionId", e => e.Read("StoreRequisition.View").Readable("Status", "IsActive"))
        .Add<StoreRequisitionLine>("StoreRequisitionLineId", e => e.Read("StoreRequisition.View").Readable("StoreRequisitionId", "WorkOrderMaterialId", "IsActive"));

    private const string LiveLine = """
        { "entity": "StoreRequisitionLine", "permission": "WorkOrder.Edit", "match": { "WorkOrderMaterialId": "line" }, "where": { "IsActive": true },
          "filter": { "StoreRequisition.IsActive": true, "StoreRequisition.Status": { "notIn": ["Rejected", "Cancelled"] } }, "optional": true,
          "deny": [ { "when": "row.StoreRequisitionId != null", "message": { "fa": "تامین شده", "en": "Supplied." } } ] }
        """;

    [Theory]
    [InlineData("Submitted", true, true)]
    [InlineData("Cancelled", true, false)]
    [InlineData("Rejected", true, false)]
    [InlineData("Approved", false, false)]
    public async Task A_filter_picks_by_an_operator_and_by_a_value_of_a_related_row(string status, bool active, bool found)
    {
        var db = "entity-read-" + Guid.NewGuid();
        var sp = new ServiceCollection().AddScoped(_ => PemsDbContextFactory.CreateInMemory(db)).AddSingleton<IDefinitionAccess>(new Access(true)).BuildServiceProvider();
        var read = new EntityReadAction(sp.GetRequiredService<IServiceScopeFactory>(), Lines);
        using (var seed = PemsDbContextFactory.CreateInMemory(db))
        {
            var head = new StoreRequisition { RequisitionNumber = "SR-1", Status = status, IsActive = active };
            seed.StoreRequisitions.Add(head);
            seed.StoreRequisitionLines.Add(new StoreRequisitionLine { StoreRequisition = head, MaterialItemId = 1, RequestedQuantity = 1, WorkOrderMaterialId = 40, IsActive = true });
            await seed.SaveChangesAsync();
        }
        Assert.Empty(read.ValidateParameters((JsonObject)JsonNode.Parse(LiveLine)!));
        var outcome = await read.ExecuteAsync(Invocation(LiveLine, ("line", "40")), default);
        // a live requisition line is found, and the deny rule on it refuses; none found: the optional read passes
        Assert.Equal(!found, outcome.Ok);
        if (found) Assert.Equal("Supplied.", outcome.FormError?.Resolve(CultureInfo.GetCultureInfo("en")));
    }

    [Fact]
    public void A_filter_needs_a_match_and_takes_no_plain_value_of_the_entity_itself()
    {
        var action = new EntityReadAction(null!, Lines);
        var errors = action.ValidateParameters((JsonObject)JsonNode.Parse("""{ "entity": "StoreRequisitionLine", "match": { "WorkOrderMaterialId": "line" }, "filter": { "IsActive": true } }""")!);
        Assert.Contains(errors, e => e.Pointer == "/filter/IsActive");
        errors = action.ValidateParameters((JsonObject)JsonNode.Parse("""{ "entity": "StoreRequisitionLine", "filter": { "StoreRequisition.IsActive": true } }""")!);
        Assert.Contains(errors, e => e.Pointer == "/match");
    }
}
