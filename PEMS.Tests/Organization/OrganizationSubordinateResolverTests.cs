using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Organization;

/// <summary>Who works under, over and beside whom, from the positions of the organization chart.</summary>
public class OrganizationSubordinateResolverTests
{
    private static PEMSDbContext World(string name) => LetterTestWorld.NewContext("Org_" + name);

    private static void Org(PEMSDbContext ctx)
    {
        ctx.Positions.AddRange(
            new Position { PositionId = 11, Title = "Manager", IsActive = true },
            new Position { PositionId = 12, Title = "Supervisor", ParentPositionId = 11, IsActive = true },
            new Position { PositionId = 13, Title = "Engineer", ParentPositionId = 12, IsActive = true },
            new Position { PositionId = 14, Title = "Engineer 2", ParentPositionId = 12, IsActive = true });
        void Hold(int pos, int emp) => ctx.EmployeeAssignments.Add(new EmployeeAssignment { PositionId = pos, EmployeeId = emp, IsPrimary = true, IsActive = true, StartDate = DateTime.Today.AddYears(-1) });
        Hold(11, 1); Hold(12, 2); Hold(13, 3); Hold(14, 4);
        ctx.SaveChanges();
    }

    [Fact]
    public async Task OrgResolver_SubordinatesManagersAndPeersComeFromPositions()
    {
        var ctx = World(nameof(OrgResolver_SubordinatesManagersAndPeersComeFromPositions));
        Org(ctx);
        var org = new OrganizationSubordinateResolver(ctx);

        var manager = await org.GetRelationsAsync(1);
        Assert.Equal(new[] { 2, 3, 4 }, manager.Subordinates.Select(s => s.EmployeeId).OrderBy(x => x));
        Assert.Equal(1, manager.Subordinates.Single(s => s.EmployeeId == 2).Depth);
        Assert.Equal(2, manager.Subordinates.Single(s => s.EmployeeId == 3).Depth);
        Assert.Empty(manager.ManagerEmployeeIds);

        var engineer = await org.GetRelationsAsync(3);
        Assert.Equal(new[] { 2, 1 }, engineer.ManagerEmployeeIds);   // from near to far
        Assert.Equal(new[] { 4 }, engineer.PeerEmployeeIds);
        Assert.Empty(engineer.Subordinates);

        Assert.Equal(2, (await org.GetSubordinatesAsync(2, includeIndirect: false)).Count);
        // without a valid main position no relation is guessed
        var none = await org.GetRelationsAsync(7);
        Assert.Empty(none.Subordinates); Assert.Empty(none.ManagerEmployeeIds); Assert.Empty(none.PeerEmployeeIds);
    }

    [Fact]
    public async Task OrgResolver_IgnoresExpiredAndInactiveAssignmentsAndCycles()
    {
        var ctx = World(nameof(OrgResolver_IgnoresExpiredAndInactiveAssignmentsAndCycles));
        Org(ctx);
        // the assignment of employee 4 has ended: no longer under 2
        ctx.EmployeeAssignments.Single(a => a.EmployeeId == 4).EndDate = DateTime.Today.AddDays(-1);
        // a circle: the manager stands under the expert
        ctx.Positions.Single(p => p.PositionId == 11).ParentPositionId = 13;
        await ctx.SaveChangesAsync();

        var rel = await new OrganizationSubordinateResolver(ctx).GetRelationsAsync(2);
        Assert.DoesNotContain(rel.Subordinates, s => s.EmployeeId == 4);
        Assert.Contains(rel.Subordinates, s => s.EmployeeId == 3);
    }
}
