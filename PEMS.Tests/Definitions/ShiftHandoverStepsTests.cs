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

    private static ActionInvocation Invocation(string action, string user, params (string, string?)[] values)
        => new(values.ToDictionary(v => v.Item1, v => v.Item2, StringComparer.Ordinal), "en", ["Operator"], user, Shipped(action));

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
        var issued = new Permit { PermitNumber = "PTW-1", PermitType = "Hot", Title = "Weld", Status = "Issued", RequestedByEmployeeId = Outgoing, IsActive = true };
        var suspended = new Permit { PermitNumber = "PTW-2", PermitType = "Cold", Title = "Paint", Status = "Suspended", RequestedByEmployeeId = Outgoing, IsActive = true };
        var review = new Permit { PermitNumber = "PTW-3", PermitType = "Hot", Title = "Cut", Status = "UnderReview", RequestedByEmployeeId = Outgoing, IsActive = true };
        var closed = new Permit { PermitNumber = "PTW-4", PermitType = "Hot", Title = "Old", Status = "Closed", RequestedByEmployeeId = Outgoing, IsActive = true };
        ctx.Permits.AddRange(issued, suspended, review, closed);
        ctx.SaveChanges();
        ctx.WorkOrders.Add(new WorkOrder { EquipmentId = 1, WorkOrderNumber = "WO-1", WorkOrderType = "Corrective", Status = "Open", IsActive = true });
        ctx.WorkOrders.Add(new WorkOrder { EquipmentId = 1, WorkOrderNumber = "WO-2", WorkOrderType = "Corrective", Status = "Closed", IsActive = true });
        ctx.IsolationPoints.Add(new IsolationPoint { PermitId = issued.PermitId, EnergyType = "Electrical", Location = "MCC-1", Status = "Verified", IsActive = true });
        ctx.IsolationPoints.Add(new IsolationPoint { PermitId = issued.PermitId, EnergyType = "Steam", Location = "V-2", Status = "Requested", IsActive = true });
        ctx.GasTests.Add(new GasTest { PermitId = issued.PermitId, Location = "Tank T-1", TesterEmployeeId = Outgoing, TestedAt = DateTime.Now, Status = "Passed", ValidUntil = new DateTime(2099, 1, 2, 3, 4, 0), IsActive = true });
        ctx.GasTests.Add(new GasTest { PermitId = issued.PermitId, Location = "Tank T-2", TesterEmployeeId = Outgoing, TestedAt = DateTime.Now, Status = "Passed", ValidUntil = new DateTime(2020, 1, 1), IsActive = true });
        ctx.SimopsConflicts.Add(new SimopsConflict { PermitAId = issued.PermitId, PermitBId = suspended.PermitId, ConflictBasis = "Area", Severity = "High", Status = "Confirmed", RaisedByEmployeeId = Outgoing, IsActive = true });
        ctx.SaveChanges();
    }

    [Fact]
    public async Task Prepare_by_the_outgoing_employee_snapshots_the_plant_and_the_note_lines_and_writes_the_history()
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
            "ActivePermit|Permit|PTW-1 — Hot — Weld — Status: Issued",
            "SuspendedPermit|Permit|PTW-2 — Cold — Paint — Suspended",
            "OpenWorkOrder|WorkOrder|WO-1 — Corrective — Status: Open",
            "ActiveIsolation|IsolationPoint|PTW-1 / Electrical — MCC-1 — Status: Verified",
            "ValidGasTest|GasTest|PTW-1 — Tank T-1 — Valid Until 2099-01-02 03:04",
            "OpenApproval|Permit|PTW-3 — در انتظار تایید",
            "OutstandingHazard|SimopsConflict|PTW-1 vs PTW-2 — Severity High — Confirmed",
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

    // ---- the inputs of entity.createMany on their own ----

    [Theory]
    [InlineData("""{ "entity": "ShiftHandoverItem", "sources": [ { "entity": "IsolationPoint", "map": { "Description": { "text": "{Nope.PermitNumber}" } } } ] }""")]      // not a reference
    [InlineData("""{ "entity": "ShiftHandoverItem", "sources": [ { "entity": "IsolationPoint", "map": { "Description": { "text": "{Permit.Description}" } } } ] }""")]      // not readable there
    [InlineData("""{ "entity": "ShiftHandoverItem", "sources": [ { "entity": "IsolationPoint", "map": { "Description": { "text": "no place" } } } ] }""")]
    [InlineData("""{ "entity": "ShiftHandoverItem", "sources": [ { "entity": "IsolationPoint", "map": { "Description": { "text": "{Location" } } } ] }""")]                // a stray brace
    [InlineData("""{ "entity": "ShiftHandoverItem", "sources": [ { "lines": "notes", "map": { "Description": { "from": "Location" } } } ] }""")]                           // only the line
    [InlineData("""{ "entity": "ShiftHandoverItem", "sources": [ { "lines": "notes", "where": { }, "map": { "Description": { "from": "line" } } } ] }""")]                 // a line source has no where
    [InlineData("""{ "entity": "ShiftHandoverItem", "sources": [ { "lines": "", "map": { "Description": { "from": "line" } } } ] }""")]
    public void A_wrong_text_place_or_line_source_is_refused_when_the_definition_is_loaded(string parameters)
        => Assert.NotEmpty(new EntityCreateManyAction(null!, EntityCatalog.Default()).ValidateParameters((JsonObject)JsonNode.Parse(parameters)!));

    [Fact]
    public void Without_a_named_permission_the_sources_and_the_rows_they_point_to_are_read_under_their_own_right()
    {
        var parameters = """{ "entity": "ShiftHandoverItem", "sources": [ { "entity": "IsolationPoint", "map": { "Description": { "text": "{Permit.PermitNumber} {Location}" } } } ] }""";
        Assert.Empty(new EntityCreateManyAction(null!, EntityCatalog.Default()).ValidateParameters((JsonObject)JsonNode.Parse(parameters)!));
        var sp = new ServiceCollection().AddScoped(_ => PemsDbContextFactory.CreateInMemory("handover-gate-" + Guid.NewGuid()))
            .AddSingleton<IDefinitionAccess>(new Access(permission => permission != "Permit.View")).BuildServiceProvider();
        var many = new EntityCreateManyAction(sp.GetRequiredService<IServiceScopeFactory>(), EntityCatalog.Default());
        var invocation = new ActionInvocation(new Dictionary<string, string?>(), "en", ["Operator"], "out", (JsonObject)JsonNode.Parse(parameters)!);
        Assert.False(many.MayAsync(invocation, default).GetAwaiter().GetResult());
    }
}
