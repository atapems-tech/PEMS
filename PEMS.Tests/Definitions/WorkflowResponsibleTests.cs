using Microsoft.EntityFrameworkCore;
using PEMS.Application.ActorResolution;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1019 (ADR-0017): the resolver of the owner a flow names by a record field (the shape and the rows of an owner are in ModelFlowActorsTests).</summary>
public sealed class WorkflowResponsibleTests
{
    private sealed class NoActions : IRoleModuleActionService
    {
        public Task<bool> HasActionAsync(IEnumerable<string> userRoles, string module, string action) => Task.FromResult(false);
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
        var resolver = new EnterpriseActorResolver(db, new NoActions(), ShippedPersons.Over());

        var ok = await resolver.ResolveAsync(new ActorResolutionRequest("record-field.receiver", 1, new Dictionary<string, string?> { ["record.receiver"] = "u2" }));
        Assert.True(ok.IsUsable);
        Assert.Equal([2], ok.SelectedEmployeeIds);

        var empty = await resolver.ResolveAsync(new ActorResolutionRequest("record-field.receiver", 1, new Dictionary<string, string?> { ["record.receiver"] = null }));
        Assert.Equal(ActorResolutionStates.NoEligibleActor, empty.State);
        var unknown = await resolver.ResolveAsync(new ActorResolutionRequest("record-field.receiver", 1, new Dictionary<string, string?> { ["record.receiver"] = "nobody" }));
        Assert.Equal(ActorResolutionStates.NoEligibleActor, unknown.State);
    }
}
