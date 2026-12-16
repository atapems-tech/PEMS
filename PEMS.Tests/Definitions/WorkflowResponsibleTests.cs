using Microsoft.EntityFrameworkCore;
using PEMS.Application.ActorResolution;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Services;
using PEMS.Persistence.Workflow;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1019 (ADR-0017): the owner of a workflow stage as data: the requester's manager or the user in a record field; the shape check, the responsibility rows the shipper creates, and the resolver.</summary>
public sealed class WorkflowResponsibleTests
{
    private const string Sample = """
        { "module": "Services", "context": "QuotaDelivery", "name": "Quota delivery",
          "stages": [
            { "key": "manager-approval", "name": "Manager approval", "nameFa": "تأیید مدیر", "order": 1, "stageType": "Sequential", "approvalStrategy": "FirstResponse", "isMandatory": true,
              "responsible": { "kind": "requester-manager", "level": 1 } },
            { "key": "receipt", "name": "Receipt", "nameFa": "تحویل", "order": 2, "stageType": "Sequential", "approvalStrategy": "FirstResponse", "isMandatory": true,
              "responsible": { "kind": "record-field", "field": "receiver" } } ],
          "transitions": [
            { "from": null, "to": "manager-approval", "action": "Start", "priority": 0 },
            { "from": "manager-approval", "to": "receipt", "action": "Approve", "priority": 0 },
            { "from": "receipt", "to": null, "action": "Approve", "priority": 0 } ] }
        """;

    private static IReadOnlyList<DefinitionFieldError> Check(string payload) => new WorkflowDefinitionKind().Validate(payload, new DefinitionLimits());

    [Fact]
    public void A_stage_may_name_its_owner_as_data()
    {
        Assert.Empty(Check(Sample));
        var (w, problems) = ShippedWorkflow.Parse(Sample);
        Assert.Empty(problems);
        Assert.Equal("requester-manager-1", w!.Stages[0].Responsible!.Key);
        Assert.Equal("record-field.receiver", w.Stages[1].Responsible!.Key);
    }

    [Theory]
    [InlineData("{ \"kind\": \"requester-manager\", \"level\": 4 }")]
    [InlineData("{ \"kind\": \"requester-manager\", \"field\": \"x\" }")]
    [InlineData("{ \"kind\": \"record-field\" }")]
    [InlineData("{ \"kind\": \"record-field\", \"field\": \"Bad Name\" }")]
    [InlineData("{ \"kind\": \"anyone\" }")]
    public void A_wrong_owner_is_refused(string responsible)
    {
        var payload = Sample.Replace("{ \"kind\": \"record-field\", \"field\": \"receiver\" }", responsible, StringComparison.Ordinal);
        Assert.Contains(Check(payload), e => e.Code == "invalid-workflow");
    }

    [Fact]
    public void An_owner_and_a_responsibility_key_together_are_refused()
        => Assert.Contains(Check(Sample.Replace("\"responsible\": { \"kind\": \"requester-manager\", \"level\": 1 }", "\"responsible\": { \"kind\": \"requester-manager\", \"level\": 1 }, \"responsibilityKey\": \"x\"", StringComparison.Ordinal)), e => e.Code == "invalid-workflow");

    [Fact]
    public void A_workflow_without_owners_hashes_as_before()
    {
        var (w, _) = ShippedWorkflow.Parse(Sample);
        foreach (var s in w!.Stages) s.Responsible = null;
        var stripped = (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(Sample)!;
        foreach (var stage in stripped["stages"]!.AsArray()) stage!.AsObject().Remove("responsible");
        var (same, _) = ShippedWorkflow.Parse(stripped.ToJsonString());
        Assert.Equal(same!.Hash(), w.Hash());   // an absent owner adds nothing to the fingerprint, so the shipped workflows do not look changed
    }

    [Fact]
    public async Task The_shipper_gives_each_stage_its_stable_key_and_creates_the_missing_responsibility_rows_once()
    {
        await using var db = PemsDbContextFactory.CreateInMemory("wr_" + Guid.NewGuid().ToString("N"));
        var (w, _) = ShippedWorkflow.Parse(Sample);
        Assert.Equal(2, await WorkflowDefinitionApplier.EnsureResponsiblesAsync(db, w!, CancellationToken.None));
        Assert.Equal("requester-manager-1", w!.Stages[0].ResponsibilityKey);
        Assert.Equal("record-field.receiver", w.Stages[1].ResponsibilityKey);
        Assert.All(w.Stages, s => Assert.Null(s.Responsible));

        var manager = await db.WorkflowActorResponsibilities.SingleAsync(r => r.ResponsibilityKey == "requester-manager-1");
        Assert.Equal(ActorResponsibilityKinds.RequesterManager, manager.Kind);
        Assert.Equal(1, manager.ManagerLevel);
        Assert.False(string.IsNullOrWhiteSpace(manager.DisplayNameFa));
        var field = await db.WorkflowActorResponsibilities.SingleAsync(r => r.ResponsibilityKey == "record-field.receiver");
        Assert.Equal(ActorResponsibilityKinds.RecordField, field.Kind);
        Assert.Equal(ActorSelectionStrategies.SingleActor, field.SelectionStrategy);

        // a second start and a second workflow with the same shapes create nothing; a row the customer changed stays as it is
        manager.DisplayName = "Line manager";
        await db.SaveChangesAsync();
        var (again, _) = ShippedWorkflow.Parse(Sample);
        Assert.Equal(0, await WorkflowDefinitionApplier.EnsureResponsiblesAsync(db, again!, CancellationToken.None));
        Assert.Equal("Line manager", (await db.WorkflowActorResponsibilities.SingleAsync(r => r.ResponsibilityKey == "requester-manager-1")).DisplayName);
    }

    private sealed class NoActions : IRoleModuleActionService
    {
        public Task<bool> HasActionAsync(IEnumerable<string> userRoles, string module, string action) => Task.FromResult(false);
        public Task SeedDefaultsAsync() => Task.CompletedTask;
    }

    [Fact]
    public async Task A_record_field_owner_is_the_employee_of_the_user_named_in_the_field()
    {
        await using var db = PemsDbContextFactory.CreateInMemory("wr_" + Guid.NewGuid().ToString("N"));
        foreach (var id in new[] { 1, 2 })
        {
            db.Employees.Add(new Employee { EmployeeId = id, FirstName = "E" + id, LastName = "T", DepartmentId = 1, DisciplineId = 1, IsActive = true });
            db.Users.Add(new ApplicationUser { UserName = "u" + id, NormalizedUserName = "U" + id, EmployeeId = id, FullName = "u" + id });
        }
        db.WorkflowActorResponsibilities.Add(new WorkflowActorResponsibility { ResponsibilityKey = "record-field.receiver", DisplayName = "r", Kind = ActorResponsibilityKinds.RecordField, SelectionStrategy = ActorSelectionStrategies.SingleActor });
        await db.SaveChangesAsync();
        var resolver = new EnterpriseActorResolver(db, new NoActions());

        var ok = await resolver.ResolveAsync(new ActorResolutionRequest("record-field.receiver", 1, new Dictionary<string, string?> { ["record.receiver"] = "u2" }));
        Assert.True(ok.IsUsable);
        Assert.Equal([2], ok.SelectedEmployeeIds);

        var empty = await resolver.ResolveAsync(new ActorResolutionRequest("record-field.receiver", 1, new Dictionary<string, string?> { ["record.receiver"] = null }));
        Assert.Equal(ActorResolutionStates.NoEligibleActor, empty.State);
        var unknown = await resolver.ResolveAsync(new ActorResolutionRequest("record-field.receiver", 1, new Dictionary<string, string?> { ["record.receiver"] = "nobody" }));
        Assert.Equal(ActorResolutionStates.NoEligibleActor, unknown.State);
    }

    [Fact]
    public void Record_facts_are_served_for_record_types_only()
    {
        var facts = new RecordWorkflowFacts(null!, null!);
        Assert.True(facts.Supports("Services", "services-quota-delivery"));
        Assert.False(facts.Supports("PartCatalogue", "PartCatalogueRequest"));
    }
}
