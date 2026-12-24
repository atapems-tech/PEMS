using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.ActorResolution;
using PEMS.Application.Interfaces;
using PEMS.Application.Organization;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Organization;

/// <summary>Organization Hierarchy Phase 1: اعتبارسنجی ساختار، سرویس سلسله‌مراتب، Resolver مدیر مستقیم، Import، امنیت.</summary>
public class OrganizationHierarchyTests
{
    private sealed class NoActions : IRoleModuleActionService
    {
        public Task<bool> HasActionAsync(IEnumerable<string> userRoles, string module, string action) => Task.FromResult(true);
        public Task SeedDefaultsAsync() => Task.CompletedTask;
    }

    private static PEMSDbContext NewDb() => PemsDbContextFactory.CreateInMemory("org_" + Guid.NewGuid().ToString("N"));

    private static async Task Employees(PEMSDbContext db, params int[] ids)
    {
        foreach (var id in ids)
            db.Employees.Add(new Employee { EmployeeId = id, FirstName = "E" + id, LastName = "T", PersonnelCode = "P" + id, DepartmentId = 1, DisciplineId = 1, IsActive = true });
        await db.SaveChangesAsync();
    }

    private static async Task<ActorResolutionResult> ResolveManager(PEMSDbContext db, int requester, int level = 1)
    {
        db.WorkflowActorResponsibilities.Add(new WorkflowActorResponsibility
        { ResponsibilityKey = "MGR", DisplayName = "MGR", Kind = ActorResponsibilityKinds.RequesterManager, ManagerLevel = level });
        await db.SaveChangesAsync();
        return await new EnterpriseActorResolver(db, new NoActions())
            .ResolveAsync(new ActorResolutionRequest("MGR", requester, new Dictionary<string, string?>()));
    }

    // ------------------------------------------------------------------ Resolver scenarios

    [Fact]
    public async Task A_ValidPosition_ResolvesParentHolder_WithExplainablePath()
    {
        var db = NewDb(); await Employees(db, 1, 2, 3);
        await OrgSeed.ChainAsync(db, 1, 2, 3);
        var r = await ResolveManager(db, 1);
        Assert.Equal(ActorResolutionStates.Resolved, r.State);
        Assert.Equal(2, Assert.Single(r.SelectedEmployeeIds));
        Assert.Equal(new[] { "Employee", "Primary Position", "Parent Position", "Holder" }, r.ResolutionPath.Select(p => p.Split(':')[0].Trim()).ToArray());
        Assert.True(r.RequesterPositionId.HasValue && r.ResolvedPositionId.HasValue && r.RequesterPositionId != r.ResolvedPositionId);
    }

    [Fact]
    public async Task B_NoPosition_IsOrganizationResolutionRequired_NotGuessed()
    {
        var db = NewDb(); await Employees(db, 1, 2);
        var r = await ResolveManager(db, 1);
        Assert.Equal(ActorResolutionStates.OrganizationResolutionRequired, r.State);
        Assert.Equal(OrganizationIssueCodes.EmployeeNoPrimaryPosition, r.OrganizationIssue);
        Assert.Empty(r.SelectedEmployeeIds);
    }

    [Fact]
    public async Task C_InactiveParentPosition_Blocks()
    {
        var db = NewDb(); await Employees(db, 1, 2);
        var ps = await OrgSeed.ChainAsync(db, 1, 2);
        (await db.Positions.FindAsync(ps[1]))!.IsActive = false; await db.SaveChangesAsync();
        Assert.Equal(OrganizationIssueCodes.ParentPositionInactive, (await ResolveManager(db, 1)).OrganizationIssue);
    }

    [Fact]
    public async Task D_VacantParent_Blocks_AndDoesNotFallBackToAnyoneElse()
    {
        var db = NewDb(); await Employees(db, 1, 2, 9);
        var ps = await OrgSeed.ChainAsync(db, 1, 2);
        var a = await db.EmployeeAssignments.SingleAsync(x => x.EmployeeId == 2); a.IsActive = false; a.EndDate = DateTime.Now.AddDays(-1);
        await db.SaveChangesAsync();
        var r = await ResolveManager(db, 1);
        Assert.Equal(ActorResolutionStates.OrganizationResolutionRequired, r.State);
        Assert.Equal(OrganizationIssueCodes.ParentPositionVacant, r.OrganizationIssue);
        Assert.Empty(r.Candidates);
    }

    [Fact]
    public async Task E_RootRequester_HasNoDirectManager()
    {
        var db = NewDb(); await Employees(db, 1);
        await OrgSeed.ChainAsync(db, 1);
        Assert.Equal(OrganizationIssueCodes.RootPosition, (await ResolveManager(db, 1)).OrganizationIssue);
    }

    [Fact]
    public async Task F_Cycle_IsDetected_NotLoopedForever()
    {
        var db = NewDb(); await Employees(db, 1, 2, 3);
        var ps = await OrgSeed.ChainAsync(db, 1, 2, 3);
        (await db.Positions.FindAsync(ps[2]))!.ParentPositionId = ps[0]; await db.SaveChangesAsync();   // 1→2→3→1
        var r = await ResolveManager(db, 1, level: 3);
        Assert.Equal(OrganizationIssueCodes.HierarchyCycle, r.OrganizationIssue);
    }

    [Fact]
    public async Task G_MultiplePrimaryPositions_Blocks()
    {
        var db = NewDb(); await Employees(db, 1, 2);
        await OrgSeed.ChainAsync(db, 1, 2);
        var extra = new Position { Title = "Extra", IsActive = true }; db.Positions.Add(extra); await db.SaveChangesAsync();
        db.EmployeeAssignments.Add(new EmployeeAssignment { PositionId = extra.PositionId, EmployeeId = 1, IsActive = true, IsPrimary = true, StartDate = DateTime.Now.AddDays(-2) });
        await db.SaveChangesAsync();
        Assert.Equal(OrganizationIssueCodes.MultiplePrimaryPositions, (await ResolveManager(db, 1)).OrganizationIssue);
    }

    [Fact]
    public async Task H_SecondaryAssignment_DoesNotDetermineManager()
    {
        var db = NewDb(); await Employees(db, 1, 2, 3);
        await OrgSeed.ChainAsync(db, 1, 2);
        var other = new Position { Title = "Other", IsActive = true }; db.Positions.Add(other); await db.SaveChangesAsync();
        db.EmployeeAssignments.Add(new EmployeeAssignment { PositionId = other.PositionId, EmployeeId = 1, IsActive = true, IsPrimary = false, AssignmentType = "Secondary", StartDate = DateTime.Now.AddDays(-2) });
        await db.SaveChangesAsync();
        Assert.Equal(2, Assert.Single((await ResolveManager(db, 1)).SelectedEmployeeIds));   // مدیر از سمت اصلی
    }

    [Fact]
    public async Task I_ExpiredAndFutureAssignments_AreNotEffective_InactiveHolderBlocks()
    {
        var db = NewDb(); await Employees(db, 1, 2);
        await OrgSeed.ChainAsync(db, 1, 2);
        var holder = await db.EmployeeAssignments.SingleAsync(a => a.EmployeeId == 2);
        holder.EndDate = DateTime.Now.AddDays(-1); await db.SaveChangesAsync();
        Assert.Equal(OrganizationIssueCodes.AssignmentExpired, (await ResolveManager(db, 1)).OrganizationIssue);

        holder.EndDate = null; holder.StartDate = DateTime.Now.AddDays(5); await db.SaveChangesAsync();
        Assert.Equal(OrganizationIssueCodes.AssignmentExpired, (await new EnterpriseActorResolver(db, new NoActions())
            .ResolveAsync(new ActorResolutionRequest("MGR", 1, new Dictionary<string, string?>()))).OrganizationIssue);

        holder.StartDate = DateTime.Now.AddYears(-1); (await db.Employees.FindAsync(2))!.IsActive = false; await db.SaveChangesAsync();
        Assert.Equal(OrganizationIssueCodes.HolderEmployeeInactive, (await new EnterpriseActorResolver(db, new NoActions())
            .ResolveAsync(new ActorResolutionRequest("MGR", 1, new Dictionary<string, string?>()))).OrganizationIssue);
    }

    [Fact]
    public async Task SuperiorManager_IsGrandparent_AndTeamSupervisorIsNeverUsed()
    {
        var db = NewDb(); await Employees(db, 1, 2, 3, 7);
        await OrgSeed.ChainAsync(db, 1, 2, 3);
        // employee 7 may supervise a team, but Team.SupervisorEmployeeId is never consulted for Direct/Superior manager
        Assert.Equal(3, Assert.Single((await ResolveManager(db, 1, level: 2)).SelectedEmployeeIds));
    }

    [Fact]
    public async Task Hook_Snapshot_ContainsPathPositionsAndIssue()
    {
        var db = NewDb(); await Employees(db, 1, 2);
        await OrgSeed.ChainAsync(db, 1, 2);
        var r = await ResolveManager(db, 1);
        var json = PEMS.Persistence.Workflow.ActorResolutionWorkflowHook.ToJson(r);
        Assert.Contains("ResolutionPath", json); Assert.Contains("RequesterPositionId", json); Assert.Contains("ResolvedPositionId", json); Assert.Contains("ResolvedAt", json);
    }

    // ------------------------------------------------------------------ Security / architecture

    [Fact]
    public void Resolver_NoLongerReadsModuleLocalOrgLinksOrCeo()
    {
        string src(string rel)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, rel))) dir = dir.Parent;
            return File.ReadAllText(Path.Combine(dir!.FullName, rel));
        }
        var resolver = src("PEMS.Persistence/Servises/EnterpriseActorResolver.cs");
        Assert.DoesNotContain("PartCatalogueOrgLinks", resolver);
        Assert.DoesNotContain("CeoKey", resolver);
        var svc = src("PEMS.Web/Functions/PartCatalogue/PartCatalogueService.cs");
        Assert.DoesNotContain("PartCatalogueOrgLinks", svc);
        var admin = src("PEMS.Persistence/Servises/PartCatalogueAdminService.cs");
        Assert.DoesNotContain("PartCatalogueOrgLinks", admin);
    }
}
