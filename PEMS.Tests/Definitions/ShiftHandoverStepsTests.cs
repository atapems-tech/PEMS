using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Persistence.Identity;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1): the shift handover runs on the shipped screen actions (action.steps over the entity handlers), what ShiftHandoverService did: create with its first history
/// row; prepare by the outgoing employee with the snapshot of the plant (entity.createMany: the map kind <c>text</c>, a source of text lines, the named permission for the reads);
/// acknowledge by the incoming employee; complete by the outgoing one. The shipped definitions themselves are run here, on the default catalog.
/// </summary>
public sealed class ShiftHandoverStepsTests
{
    private sealed class Access(Func<string?, bool> allow) : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(allow(permission));
    }

    private sealed class NoTransaction : IActionTransaction
    {
        public Task<ActionOutcome> RunAsync(Func<Task<ActionOutcome>> body, CancellationToken ct) => body();
    }

    private const int Outgoing = 11, Incoming = 12;

    /// <summary>The steps runner over the default catalog; the user "out" is the outgoing employee, "in" the incoming one, "other" has no employee.</summary>
    private static (StepsAction Steps, string Db) Setup(Func<string?, bool>? allow = null)
    {
        var db = "handover-" + Guid.NewGuid();
        var catalog = EntityCatalog.Default();
        // one provider: the steps runner reads the acting employee from the same database the handlers write to
        var services = new ServiceCollection().AddScoped(_ => PemsDbContextFactory.CreateInMemory(db)).AddSingleton<IDefinitionAccess>(new Access(allow ?? (_ => true)))
            .AddSingleton<IEnumerable<IActionHandler>>(sp =>
            {
                var scopes = sp.GetRequiredService<IServiceScopeFactory>();
                return [new EntityCreateAction(scopes, catalog), new EntityUpdateAction(scopes, catalog), new EntityCreateManyAction(scopes, catalog)];
            }).BuildServiceProvider();
        using (var seed = PemsDbContextFactory.CreateInMemory(db))
        {
            seed.Employees.Add(new Employee { EmployeeId = Outgoing, FirstName = "Omid", LastName = "O", IsActive = true });
            seed.Employees.Add(new Employee { EmployeeId = Incoming, FirstName = "Iraj", LastName = "I", IsActive = true });
            seed.Employees.Add(new Employee { EmployeeId = 13, FirstName = "Gone", LastName = "G", IsActive = false });
            seed.Users.Add(new ApplicationUser { UserName = "out", NormalizedUserName = "OUT", EmployeeId = Outgoing });
            seed.Users.Add(new ApplicationUser { UserName = "in", NormalizedUserName = "IN", EmployeeId = Incoming });
            seed.Users.Add(new ApplicationUser { UserName = "other", NormalizedUserName = "OTHER" });
            seed.SaveChanges();
        }
        return (new StepsAction(services, new NoTransaction()), db);
    }

    private static JsonObject Shipped(string action) => (JsonObject)ShippedDefinitions.Payload("action", action)["parameters"]!;

    /// <summary>SCRUM-1350: the shipped action without the sources that read a model: their reads need SQL Server; the texts they write are checked on their own below.</summary>
    private static JsonObject InMemory(string action)
    {
        var parameters = (JsonObject)Shipped(action).DeepClone();
        foreach (var step in parameters["steps"]!.AsArray().OfType<JsonObject>())
            if (step["parameters"]!["sources"] is JsonArray sources)
                foreach (var source in sources.OfType<JsonObject>().Where(EntityCreateManyModels.Is).ToList()) sources.Remove(source);
        return parameters;
    }

    private static ActionInvocation Invocation(string action, string user, params (string, string?)[] values)
        => new(values.ToDictionary(v => v.Item1, v => v.Item2, StringComparer.Ordinal), "en", ["Operator"], user, InMemory(action));

    private static string En(ActionOutcome outcome) => outcome.FormError?.Resolve(CultureInfo.GetCultureInfo("en")) ?? string.Join(" | ", outcome.FieldErrors?.Select(e => e.Key + ": " + e.Value.Resolve(CultureInfo.GetCultureInfo("en"))) ?? []);

    private static async Task<int> CreateAsync(StepsAction steps, string db, string? notes = null)
    {
        var outcome = await steps.ExecuteAsync(Invocation("shift-handover-create", "out", ("outgoingEmployeeId", "11"), ("incomingEmployeeId", "12"), ("shiftLabel", "Day"), ("handoverDate", "2026-03-09 18:00"), ("notes", notes)), default);
        Assert.True(outcome.Ok, En(outcome));
        using var ctx = PemsDbContextFactory.CreateInMemory(db);
        return (await ctx.ShiftHandovers.OrderByDescending(x => x.ShiftHandoverId).FirstAsync()).ShiftHandoverId;
    }

    private static string Id(int id) => id.ToString(CultureInfo.InvariantCulture);

    [Theory]
    [InlineData("shift-handover-create", "ShiftHandover.Create")]
    [InlineData("shift-handover-prepare", "ShiftHandover.Prepare")]
    [InlineData("shift-handover-acknowledge", "ShiftHandover.Acknowledge")]
    [InlineData("shift-handover-complete", "ShiftHandover.Complete")]
    public void Each_shipped_action_is_steps_under_its_old_permission_and_loads_without_an_error(string action, string permission)
    {
        var payload = ShippedDefinitions.Payload("action", action);
        Assert.Equal("action.steps", (string?)payload["handler"]);
        Assert.Equal(permission, (string?)payload["permission"]);
        var (steps, _) = Setup();
        Assert.Empty(steps.ValidateParameters(Shipped(action)));
        Assert.All(((JsonArray)Shipped(action)["steps"]!).Select(s => (string?)s!["parameters"]!["permission"]), named => Assert.Equal(permission, named));
    }

    [Fact]
    public async Task Create_writes_a_draft_handover_and_its_first_history_row()
    {
        var (steps, db) = Setup();
        var id = await CreateAsync(steps, db, "check pump P-101");
        using var ctx = PemsDbContextFactory.CreateInMemory(db);
        var handover = await ctx.ShiftHandovers.SingleAsync();
        Assert.Equal((Outgoing, Incoming, "Day", "Draft", true), (handover.OutgoingEmployeeId, handover.IncomingEmployeeId, handover.ShiftLabel, handover.Status, handover.IsActive));
        Assert.Equal(new DateTime(2026, 3, 9, 18, 0, 0), handover.HandoverDate);
        var history = await ctx.ShiftHandoverStatusHistories.SingleAsync();
        Assert.Equal((id, "", "Draft", (int?)Outgoing, "ایجاد اولیه"), (history.ShiftHandoverId, history.FromStatus, history.ToStatus, history.ChangedById, history.Reason));
    }

    [Fact]
    public async Task Create_refuses_the_same_employee_twice_and_an_employee_that_is_not_active()
    {
        var (steps, db) = Setup();
        var same = await steps.ExecuteAsync(Invocation("shift-handover-create", "out", ("outgoingEmployeeId", "11"), ("incomingEmployeeId", "11"), ("handoverDate", "2026-03-09 18:00")), default);
        Assert.False(same.Ok);
        Assert.Equal("The outgoing and the incoming employee must differ.", En(same));
        var gone = await steps.ExecuteAsync(Invocation("shift-handover-create", "out", ("outgoingEmployeeId", "11"), ("incomingEmployeeId", "13"), ("handoverDate", "2026-03-09 18:00")), default);
        Assert.False(gone.Ok);
        Assert.Contains("The incoming employee was not found.", En(gone));
        using var ctx = PemsDbContextFactory.CreateInMemory(db);
        Assert.Empty(await ctx.ShiftHandovers.ToListAsync());
        Assert.Empty(await ctx.ShiftHandoverStatusHistories.ToListAsync());
    }

    private static void SeedPlant(string db)
    {
        using var ctx = PemsDbContextFactory.CreateInMemory(db);
        ctx.WorkOrders.Add(new WorkOrder { EquipmentId = 1, WorkOrderNumber = "WO-1", WorkOrderType = "Corrective", Status = "Open", IsActive = true });
        ctx.WorkOrders.Add(new WorkOrder { EquipmentId = 1, WorkOrderNumber = "WO-2", WorkOrderType = "Corrective", Status = "Closed", IsActive = true });
        ctx.SaveChanges();
    }

    [Fact]
    public async Task Prepare_by_the_outgoing_employee_snapshots_the_open_work_orders_and_the_note_lines_and_writes_the_history()
    {
        // the reads of the snapshot need no permit or work order right of their own: the named permission of the step stands for them
        var (steps, db) = Setup(permission => permission is not null && permission.StartsWith("ShiftHandover.", StringComparison.Ordinal));
        SeedPlant(db);
        var id = await CreateAsync(steps, db, "check pump P-101\r\n\r\n  call the lab  ");

        var prepared = await steps.ExecuteAsync(Invocation("shift-handover-prepare", "out", ("id", Id(id))), default);
        Assert.True(prepared.Ok, En(prepared));

        using var ctx = PemsDbContextFactory.CreateInMemory(db);
        var handover = await ctx.ShiftHandovers.SingleAsync();
        Assert.Equal("Prepared", handover.Status);
        Assert.NotNull(handover.PreparedDate);
        var items = await ctx.ShiftHandoverItems.OrderBy(x => x.ShiftHandoverItemId).ToListAsync();
        Assert.All(items, i => Assert.Equal(id, i.ShiftHandoverId));
        Assert.Equal(
        [
            "OpenWorkOrder|WorkOrder|WO-1 — Corrective — Status: Open",
            "OutstandingAction||check pump P-101",
            "OutstandingAction||call the lab",
        ], items.Select(i => $"{i.ItemType}|{i.ReferenceType}|{i.Description}"));
        Assert.All(items.Where(i => i.ItemType != "OutstandingAction"), i => Assert.NotNull(i.ReferenceId));
        Assert.All(items.Where(i => i.ItemType == "OutstandingAction"), i => Assert.Null(i.ReferenceId));
        var history = await ctx.ShiftHandoverStatusHistories.OrderBy(x => x.ShiftHandoverStatusHistoryId).LastAsync();
        Assert.Equal(("Draft", "Prepared", (int?)Outgoing, "آماده‌سازی و ثبت وضعیت لحظه‌ای عملیات"), (history.FromStatus, history.ToStatus, history.ChangedById, history.Reason));
    }

    [Fact]
    public async Task Each_step_is_only_for_its_employee_and_only_from_its_status()
    {
        var (steps, db) = Setup();
        var id = await CreateAsync(steps, db);

        // prepare: not the incoming employee, not a user without an employee
        Assert.Equal("Only the outgoing employee may prepare this shift handover.", En(await steps.ExecuteAsync(Invocation("shift-handover-prepare", "in", ("id", Id(id))), default)));
        Assert.Equal("Only the outgoing employee may prepare this shift handover.", En(await steps.ExecuteAsync(Invocation("shift-handover-prepare", "other", ("id", Id(id))), default)));
        // acknowledge before prepare: the status refuses, with the status in the text as before
        Assert.Equal("The step from «Draft» to «Acknowledged» is not allowed.", En(await steps.ExecuteAsync(Invocation("shift-handover-acknowledge", "in", ("id", Id(id))), default)));

        Assert.True((await steps.ExecuteAsync(Invocation("shift-handover-prepare", "out", ("id", Id(id))), default)).Ok);
        // a second prepare is refused and adds no item
        Assert.Equal("The step from «Prepared» to «Prepared» is not allowed.", En(await steps.ExecuteAsync(Invocation("shift-handover-prepare", "out", ("id", Id(id))), default)));
        Assert.Equal("Only the incoming employee may acknowledge this shift handover.", En(await steps.ExecuteAsync(Invocation("shift-handover-acknowledge", "out", ("id", Id(id))), default)));
        Assert.True((await steps.ExecuteAsync(Invocation("shift-handover-acknowledge", "in", ("id", Id(id))), default)).Ok);
        Assert.Equal("Only the outgoing employee may complete this shift handover.", En(await steps.ExecuteAsync(Invocation("shift-handover-complete", "in", ("id", Id(id))), default)));
        Assert.True((await steps.ExecuteAsync(Invocation("shift-handover-complete", "out", ("id", Id(id))), default)).Ok);
        Assert.Equal("The step from «Completed» to «Completed» is not allowed.", En(await steps.ExecuteAsync(Invocation("shift-handover-complete", "out", ("id", Id(id))), default)));

        using var ctx = PemsDbContextFactory.CreateInMemory(db);
        var handover = await ctx.ShiftHandovers.SingleAsync();
        Assert.Equal("Completed", handover.Status);
        Assert.NotNull(handover.AcknowledgedDate);
        Assert.NotNull(handover.CompletedDate);
        Assert.Equal(["->Draft:11", "Draft->Prepared:11", "Prepared->Acknowledged:12", "Acknowledged->Completed:11"],
            (await ctx.ShiftHandoverStatusHistories.OrderBy(x => x.ShiftHandoverStatusHistoryId).ToListAsync()).Select(h => $"{h.FromStatus}->{h.ToStatus}:{h.ChangedById}"));
    }

    [Fact]
    public async Task A_user_without_the_permission_of_the_step_is_refused()
    {
        var (steps, db) = Setup();
        var id = await CreateAsync(steps, db);
        var (closed, _) = Setup(_ => false);
        Assert.False(await closed.MayAsync(Invocation("shift-handover-prepare", "out", ("id", Id(id))), default));
    }

    // ---- the rows of the models (SCRUM-1350) ----

    private static JsonArray Sources() => (JsonArray)Shipped("shift-handover-prepare")["steps"]!.AsArray().Single(s => (string?)s!["as"] == "items")!["parameters"]!["sources"]!;
    private static RecordType Model(string key) => ModelRecords.Parse(key.Split('.')[0], key.Split('.')[1], ShippedDefinitions.Payload("model", key));

    [Fact]
    public void The_snapshot_lists_the_plant_in_the_old_order_with_the_old_texts()
    {
        var permit = new Dictionary<string, object?> { ["id"] = 1, ["permit-number"] = "PTW-1", ["permit-type"] = "Hot", ["title"] = "Weld", ["state"] = "issued", ["state.stored"] = "Issued" };
        var other = new Dictionary<string, object?> { ["id"] = 2, ["permit-number"] = "PTW-2" };
        var pointed = new Dictionary<int, Dictionary<string, object?>> { [1] = permit, [2] = other };
        var rows = new Dictionary<string, Dictionary<string, object?>>
        {
            ["permits.permit"] = permit,
            ["permits.isolation-point"] = new() { ["id"] = 3, ["permit"] = 1, ["energy-type"] = "Electrical", ["location"] = "MCC-1", ["state"] = "verified", ["state.stored"] = "Verified" },
            ["permits.gas-test"] = new() { ["id"] = 4, ["permit"] = 1, ["location"] = "Tank T-1", ["state"] = "passed", ["valid-until"] = new DateTime(2099, 1, 2, 3, 4, 0) },
            ["permits.simops-conflict"] = new() { ["id"] = 5, ["permit-a"] = 1, ["permit-b"] = 2, ["severity"] = "High", ["state"] = "confirmed", ["state.stored"] = "Confirmed" },
        };
        var texts = new List<string>();
        foreach (var source in Sources().OfType<JsonObject>())
        {
            var map = (JsonObject)source["map"]!;
            if (!EntityCreateManyModels.Is(source)) { texts.Add((string)map["ItemType"]!["value"]!); continue; }
            var model = (string)source["recordType"]!;
            var row = rows[model];
            var read = new EntityCreateManyModels.Read([row], EntityCreateManyModels.Names(map).Pointed.Keys.ToDictionary(k => k, _ => (IReadOnlyDictionary<int, Dictionary<string, object?>>)pointed));
            string? Of(string property) => EntityCreateManyModels.Value((JsonObject)map[property]!, row, read, new Dictionary<string, string?> { ["id"] = "70" });
            Assert.Equal("70", Of("ShiftHandoverId"));
            Assert.Equal(EntityJson.Show(row["id"]), Of("ReferenceId"));
            texts.Add($"{Of("ItemType")}|{Of("ReferenceType")}|{Of("Description")}");
        }
        Assert.Equal(
        [
            "ActivePermit|Permit|PTW-1 — Hot — Weld — Status: Issued",
            "SuspendedPermit|Permit|PTW-1 — Hot — Weld — Suspended",
            "OpenWorkOrder",
            "ActiveIsolation|IsolationPoint|PTW-1 / Electrical — MCC-1 — Status: Verified",
            "ValidGasTest|GasTest|PTW-1 — Tank T-1 — Valid Until 2099-01-02 03:04",
            "OpenApproval|Permit|PTW-1 — در انتظار تایید",
            "OutstandingHazard|SimopsConflict|PTW-1 vs PTW-2 — Severity High — Confirmed",
            "OutstandingAction",
        ], texts);
    }

    [Fact]
    public void Every_place_and_condition_of_the_snapshot_is_a_field_of_its_model_and_only_active_rows_are_taken()
    {
        foreach (var source in Sources().OfType<JsonObject>().Where(EntityCreateManyModels.Is))
        {
            var type = Model((string)source["recordType"]!);
            var (own, pointed) = EntityCreateManyModels.Names((JsonObject)source["map"]!);
            Assert.All(own, n => Assert.NotNull(RecordFields.Of(type, n)));
            Assert.All(EntityCreateManyModels.StoredNames((JsonObject)source["map"]!), n => Assert.Equal("status", type.Field(n)!.Type));
            foreach (var (lookup, fields) in pointed)
            {
                Assert.Equal("lookup", type.Field(lookup)!.Type);
                Assert.All(fields, f => Assert.NotNull(RecordFields.Of(Model(type.Field(lookup)!.Target!), f)));
            }
            var where = (JsonObject)source["where"]!;
            Assert.All(where, w => Assert.NotNull(RecordFields.Of(type, w.Key)));
            Assert.True((bool)where["is-active"]!);
        }
        Assert.Equal("$now", (string?)Sources().OfType<JsonObject>().Single(s => (string?)s["recordType"] == "permits.gas-test")["where"]!["valid-until"]!["gte"]);
        foreach (var entity in new[] { "Permit", "IsolationPoint", "GasTest", "SimopsConflict" }) Assert.Null(EntityCatalog.Default().Get(entity));
    }

    [Theory]
    [InlineData("permits.permit")]
    [InlineData("permits.isolation-point")]
    [InlineData("permits.gas-test")]
    [InlineData("permits.simops-conflict")]
    public void The_permit_rows_belong_to_the_readers_of_permits(string model)
    {
        var access = ShippedDefinitions.ContainerPayload("model", model)["access"]!;
        Assert.Equal("none", (string?)access["rowAccess"]!["default"]);
        Assert.Equal(["Permit.View"], access["rowAccess"]!["rules"]!.AsArray().Select(r => (string?)r!["permission"]).OfType<string>());
        Assert.Contains("read", access["everyone"]!.AsArray().Select(v => (string)v!));
    }

    // ---- the inputs of entity.createMany on their own ----

    [Theory]
    [InlineData("""{ "recordType": "shop.test", "map": { "Description": { "from": "place" } } }""", null)]
    [InlineData("""{ "recordType": "shop.test", "where": { "status": { "in": [ "a" ] } }, "sort": "-place", "limit": 5, "map": { "Description": { "text": "{order.number} {at:yyyy}" } } }""", null)]
    [InlineData("""{ "recordType": "no model", "map": { "Description": { "from": "place" } } }""", "/sources/0/recordType")]
    [InlineData("""{ "recordType": "shop.test", "entity": "WorkOrder", "map": { "Description": { "from": "place" } } }""", "/sources/0/entity")]
    [InlineData("""{ "recordType": "shop.test", "sort": "a b", "map": { "Description": { "from": "place" } } }""", "/sources/0/sort")]
    [InlineData("""{ "recordType": "shop.test", "limit": 0, "map": { "Description": { "from": "place" } } }""", "/sources/0/limit")]
    [InlineData("""{ "recordType": "shop.test" }""", "/sources/0/map")]
    [InlineData("""{ "recordType": "shop.test", "map": { "Nope": { "from": "place" } } }""", "/sources/0/map/Nope")]
    [InlineData("""{ "recordType": "shop.test", "map": { "Description": { "text": "no place" } } }""", "/sources/0/map/Description")]
    [InlineData("""{ "recordType": "shop.test", "map": { "Description": { "text": "{place" } } }""", "/sources/0/map/Description")]
    [InlineData("""{ "recordType": "shop.test", "map": { "Description": { "template": "{place}" } } }""", "/sources/0/map/Description")]
    public void A_model_source_is_checked_when_the_definition_is_loaded(string source, string? pointer)
    {
        var parameters = new JsonObject { ["entity"] = "ShiftHandoverItem", ["sources"] = new JsonArray(JsonNode.Parse(source)) };
        var errors = new EntityCreateManyAction(null!, EntityCatalog.Default()).ValidateParameters(parameters);
        if (pointer is null) Assert.Empty(errors); else Assert.Contains(errors, e => e.Pointer == pointer);
    }

    [Fact]
    public void An_empty_place_of_a_model_source_is_replaced_by_nothing()
    {
        var read = new EntityCreateManyModels.Read([], new Dictionary<string, IReadOnlyDictionary<int, Dictionary<string, object?>>>());
        var row = new Dictionary<string, object?> { ["id"] = 1, ["place"] = null, ["order"] = null };
        string? Of(string spec, params (string Name, object? Value)[] more)
            => EntityCreateManyModels.Value((JsonObject)JsonNode.Parse(spec)!, new(row.Concat(more.Select(m => KeyValuePair.Create(m.Name, m.Value)))), read, new Dictionary<string, string?>());
        Assert.Equal(" -  - end", Of("""{ "text": "{order.number} - {place} - end" }"""));
        Assert.Equal("(Under Review)", Of("""{ "text": "({state.stored})" }""", ("state.stored", "Under Review")));
        Assert.Equal("()", Of("""{ "text": "({state.stored})" }"""));
        Assert.Null(Of("""{ "from": "place" }"""));
        Assert.Null(Of("""{ "value": null }"""));
        Assert.Equal("7", Of("""{ "value": 7 }"""));
    }


    [Theory]
    [InlineData("""{ "entity": "ShiftHandoverItem", "sources": [ { "entity": "WorkOrder", "map": { "Description": { "text": "{Nope.TagNumber}" } } } ] }""")]      // not a reference
    [InlineData("""{ "entity": "ShiftHandoverItem", "sources": [ { "entity": "WorkOrder", "map": { "Description": { "text": "{Equipment.RowVersion}" } } } ] }""")]      // not readable there
    [InlineData("""{ "entity": "ShiftHandoverItem", "sources": [ { "entity": "WorkOrder", "map": { "Description": { "text": "no place" } } } ] }""")]
    [InlineData("""{ "entity": "ShiftHandoverItem", "sources": [ { "entity": "WorkOrder", "map": { "Description": { "text": "{WorkOrderNumber" } } } ] }""")]                // a stray brace
    [InlineData("""{ "entity": "ShiftHandoverItem", "sources": [ { "lines": "notes", "map": { "Description": { "from": "Location" } } } ] }""")]                           // only the line
    [InlineData("""{ "entity": "ShiftHandoverItem", "sources": [ { "lines": "notes", "where": { }, "map": { "Description": { "from": "line" } } } ] }""")]                 // a line source has no where
    [InlineData("""{ "entity": "ShiftHandoverItem", "sources": [ { "lines": "", "map": { "Description": { "from": "line" } } } ] }""")]
    public void A_wrong_text_place_or_line_source_is_refused_when_the_definition_is_loaded(string parameters)
        => Assert.NotEmpty(new EntityCreateManyAction(null!, EntityCatalog.Default()).ValidateParameters((JsonObject)JsonNode.Parse(parameters)!));

    [Fact]
    public void Without_a_named_permission_the_sources_and_the_rows_they_point_to_are_read_under_their_own_right()
    {
        var parameters = """{ "entity": "ShiftHandoverItem", "sources": [ { "entity": "WorkOrder", "map": { "Description": { "text": "{Equipment.TagNumber} {WorkOrderNumber}" } } } ] }""";
        Assert.Empty(new EntityCreateManyAction(null!, EntityCatalog.Default()).ValidateParameters((JsonObject)JsonNode.Parse(parameters)!));
        var sp = new ServiceCollection().AddScoped(_ => PemsDbContextFactory.CreateInMemory("handover-gate-" + Guid.NewGuid()))
            .AddSingleton<IDefinitionAccess>(new Access(permission => permission != "Equipment.View")).BuildServiceProvider();
        var many = new EntityCreateManyAction(sp.GetRequiredService<IServiceScopeFactory>(), EntityCatalog.Default());
        var invocation = new ActionInvocation(new Dictionary<string, string?>(), "en", ["Operator"], "out", (JsonObject)JsonNode.Parse(parameters)!);
        Assert.False(many.MayAsync(invocation, default).GetAwaiter().GetResult());
    }
}
