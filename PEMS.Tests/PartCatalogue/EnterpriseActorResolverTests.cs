using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.ActorResolution;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.PartCatalogue;

/// <summary>Who may act: position, role, scope, commodity, manager, separation of duties, active or not, valid assignment, right, and a certain choice.</summary>
public class EnterpriseActorResolverTests
{
    private const string Key = "TestResp";
    private const int Requester = 1;

    private sealed class Fx
    {
        public required PEMSDbContext Db { get; init; }
        public required FakePermissionService Permissions { get; init; }
        public required EnterpriseActorResolver Resolver { get; init; }

        /// <summary>The rows of the models that are a source of persons.</summary>
        public required FakeRecordRows Rows { get; init; }

        private int _row;

        public int CommodityGroup() { Rows.Add(ShippedPersons.CommodityGroup, ++_row, ("is-active", true)); return _row; }

        public void Responsible(int group, int? position = null, int? employee = null, int priority = 0, bool active = true, DateTime? to = null, string key = Key)
            => Rows.Add(ShippedPersons.Commodity, ++_row, ("responsibility-key", key), ("commodity-group", group), ("position", position), ("employee", employee), ("priority", priority),
                ("valid-from", null), ("valid-to", to), ("is-active", active));

        public void InPool(int employee, string key = Key, bool active = true) => Rows.Add(ShippedPersons.Pool, ++_row, ("step-key", key), ("employee", employee), ("is-active", active));
        private int _roleSeq;
        private readonly Dictionary<string, int> _roleIds = new();

        public async Task<int> Emp(int id, int dept = 1, int disc = 1, bool active = true, params string[] roles)
        {
            Db.Employees.Add(new Employee { EmployeeId = id, FirstName = "E" + id, LastName = "T", DepartmentId = dept, DisciplineId = disc, IsActive = active });
            var u = new ApplicationUser { UserName = "u" + id, NormalizedUserName = "U" + id, EmployeeId = id, FullName = "u" + id };
            Db.Users.Add(u);
            await Db.SaveChangesAsync();
            foreach (var role in roles)
            {
                if (!_roleIds.TryGetValue(role, out var rid))
                {
                    var r = new ApplicationRole(role) { NormalizedName = role.ToUpperInvariant() };
                    Db.Roles.Add(r);
                    await Db.SaveChangesAsync();
                    _roleIds[role] = rid = r.Id;
                    _roleSeq++;
                }
                Db.UserRoles.Add(new IdentityUserRole<int> { UserId = u.Id, RoleId = rid });
            }
            await Db.SaveChangesAsync();
            return id;
        }

        public async Task<int> Position(string title, int? holder, DateTime? start = null, DateTime? end = null, bool active = true)
        {
            var p = new Position { Title = title, IsActive = true };
            Db.Positions.Add(p);
            await Db.SaveChangesAsync();
            if (holder.HasValue)
                Db.EmployeeAssignments.Add(new EmployeeAssignment { PositionId = p.PositionId, EmployeeId = holder.Value, IsActive = active, StartDate = start ?? DateTime.Now.AddYears(-1), EndDate = end });
            await Db.SaveChangesAsync();
            return p.PositionId;
        }

        public async Task<WorkflowActorResponsibility> Resp(string kind = ActorResponsibilityKinds.PositionScope, string strategy = ActorSelectionStrategies.Queue,
            string scope = ActorResponsibilityScopes.None, string? scopeValue = null, string? role = null, string? perm = null, int[]? positions = null, int? level = null)
        {
            var r = new WorkflowActorResponsibility
            {
                ResponsibilityKey = Key, DisplayName = Key, Kind = kind, SelectionStrategy = strategy, ScopeType = scope, ScopeValue = scopeValue,
                RoleName = role, ManagerLevel = level, RequiredModule = perm == null ? null : "PartCatalogue", RequiredAction = perm
            };
            for (var i = 0; i < (positions?.Length ?? 0); i++)
                r.Positions.Add(new WorkflowActorResponsibilityPosition { PositionId = positions![i], Priority = i + 1 });
            Db.WorkflowActorResponsibilities.Add(r);
            await Db.SaveChangesAsync();
            return r;
        }

        public Task<ActorResolutionResult> Resolve(int requester = Requester, Dictionary<string, string?>? ctx = null) =>
            Resolver.ResolveAsync(new ActorResolutionRequest(Key, requester, ctx ?? new Dictionary<string, string?>()));
    }

    private static async Task<Fx> NewFx()
    {
        var db = PemsDbContextFactory.CreateInMemory("ar_" + Guid.NewGuid().ToString("N"));
        var permissions = new FakePermissionService { AllowAll = false };
        var rows = new FakeRecordRows();
        var fx = new Fx { Db = db, Permissions = permissions, Rows = rows, Resolver = new EnterpriseActorResolver(db, permissions, ShippedPersons.Over(rows)) };
        await fx.Emp(Requester, roles: "Reviewer");
        return fx;
    }

    [Fact]
    public async Task NoConfiguration_WhenResponsibilityDoesNotExist()
    {
        var fx = await NewFx();
        var r = await fx.Resolve();
        Assert.Equal(ActorResolutionStates.NoConfiguration, r.State);
        Assert.False(r.IsUsable);
    }

    [Fact]
    public async Task PositionHolder_Resolves_WithReason()
    {
        var fx = await NewFx();
        var emp = await fx.Emp(2, roles: "Reviewer");
        var pos = await fx.Position("Spare Parts Specialist", emp);
        await fx.Resp(positions: new[] { pos });

        var r = await fx.Resolve();
        Assert.Equal(ActorResolutionStates.Resolved, r.State);
        var c = Assert.Single(r.Candidates);
        Assert.Equal(2, c.EmployeeId);
        Assert.Contains("Spare Parts Specialist", c.Reason);
    }

    [Theory]
    [InlineData(0, ActorResolutionStates.Resolved)]
    [InlineData(-1, ActorResolutionStates.NoEligibleActor)]
    public async Task The_last_day_of_an_assignment_counts_whole(int lastDay, string state)
    {
        var fx = await NewFx();
        var emp = await fx.Emp(2, roles: "Reviewer");
        await fx.Resp(positions: new[] { await fx.Position("Spare Parts Specialist", emp, end: DateTime.Today.AddDays(lastDay)) });

        Assert.Equal(state, (await fx.Resolve()).State);
    }

    [Fact]
    public async Task EmptyPosition_IsNoEligibleActor_NotNoConfiguration()
    {
        var fx = await NewFx();
        var pos = await fx.Position("Vacant", null);
        await fx.Resp(positions: new[] { pos });
        var r = await fx.Resolve();
        Assert.Equal(ActorResolutionStates.NoEligibleActor, r.State);
    }

    [Fact]
    public async Task PositionWithoutPositionOrRole_IsNoConfiguration()
    {
        var fx = await NewFx();
        await fx.Resp();
        Assert.Equal(ActorResolutionStates.NoConfiguration, (await fx.Resolve()).State);
    }

    [Fact]
    public async Task RoleOnly_ResolvesUsersInRole()
    {
        var fx = await NewFx();
        await fx.Emp(2, roles: "Cataloguer");
        await fx.Emp(3, roles: "Other");
        await fx.Resp(role: "Cataloguer");
        var r = await fx.Resolve();
        Assert.Equal(new[] { 2 }, r.Candidates.Select(c => c.EmployeeId).ToArray());
    }

    [Fact]
    public async Task PositionAndRole_BothRequired()
    {
        var fx = await NewFx();
        var e2 = await fx.Emp(2, roles: "Reviewer");
        var pos = await fx.Position("P", e2);
        await fx.Resp(positions: new[] { pos }, role: "Cataloguer");
        var r = await fx.Resolve();
        Assert.Equal(ActorResolutionStates.MissingPermission, r.State);
    }

    [Fact]
    public async Task RequesterIsNeverEligible_AndRequesterOnlyIsDiagnosed()
    {
        var fx = await NewFx();
        var pos = await fx.Position("P", Requester);
        await fx.Resp(positions: new[] { pos });
        var r = await fx.Resolve();
        Assert.Equal(ActorResolutionStates.RequesterOnly, r.State);
        Assert.Contains(r.Excluded, x => x.EmployeeId == Requester && x.Code == ActorResolutionStates.RequesterOnly);
    }

    [Fact]
    public async Task InactiveEmployee_IsExcluded()
    {
        var fx = await NewFx();
        var e2 = await fx.Emp(2, active: false, roles: "Reviewer");
        var pos = await fx.Position("P", e2);
        await fx.Resp(positions: new[] { pos });
        Assert.Equal(ActorResolutionStates.InactiveActor, (await fx.Resolve()).State);
    }

    [Fact]
    public async Task ExpiredAndFutureAssignments_AreExcluded()
    {
        var fx = await NewFx();
        var e2 = await fx.Emp(2, roles: "Reviewer");
        var e3 = await fx.Emp(3, roles: "Reviewer");
        var expired = await fx.Position("Expired", e2, end: DateTime.Now.AddDays(-1));
        var future = await fx.Position("Future", e3, start: DateTime.Now.AddDays(5));
        await fx.Resp(positions: new[] { expired, future });
        var r = await fx.Resolve();
        Assert.Equal(ActorResolutionStates.InactiveActor, r.State);
        Assert.Equal(2, r.Excluded.Count);
    }

    [Fact]
    public async Task InactiveAssignmentRow_IsIgnored()
    {
        var fx = await NewFx();
        var e2 = await fx.Emp(2, roles: "Reviewer");
        var pos = await fx.Position("P", e2, active: false);
        await fx.Resp(positions: new[] { pos });
        Assert.Equal(ActorResolutionStates.NoEligibleActor, (await fx.Resolve()).State);
    }

    [Fact]
    public async Task MissingPermission_IsExcluded_AndGrantedPermissionPasses()
    {
        var fx = await NewFx();
        var e2 = await fx.Emp(2, roles: "Plain");
        var e3 = await fx.Emp(3, roles: "Reviewer");
        var p2 = await fx.Position("P2", e2);
        var p3 = await fx.Position("P3", e3);
        fx.Permissions.Granted.Add(("Reviewer", "PartCatalogue", "Review"));
        await fx.Resp(positions: new[] { p2, p3 }, perm: "Review");

        var r = await fx.Resolve();
        Assert.Equal(ActorResolutionStates.Resolved, r.State);
        Assert.Equal(3, Assert.Single(r.Candidates).EmployeeId);
        Assert.Contains(r.Excluded, x => x.EmployeeId == 2 && x.Code == ActorResolutionStates.MissingPermission);
    }

    [Fact]
    public async Task EmployeeWithoutUserAccount_FailsPermissionCheck()
    {
        var fx = await NewFx();
        fx.Db.Employees.Add(new Employee { EmployeeId = 5, FirstName = "NoUser", LastName = "T", IsActive = true });
        await fx.Db.SaveChangesAsync();
        var pos = await fx.Position("P", 5);
        await fx.Resp(positions: new[] { pos }, perm: "Review");
        Assert.Equal(ActorResolutionStates.MissingPermission, (await fx.Resolve()).State);
    }

    [Fact]
    public async Task DepartmentScope_FiltersByEmployeeDepartment()
    {
        var fx = await NewFx();
        var inDept = await fx.Emp(2, dept: 7, roles: "Reviewer");
        var outDept = await fx.Emp(3, dept: 8, roles: "Reviewer");
        var p1 = await fx.Position("A", inDept); var p2 = await fx.Position("B", outDept);
        await fx.Resp(positions: new[] { p1, p2 }, scope: ActorResponsibilityScopes.Department, scopeValue: "7");

        var r = await fx.Resolve();
        Assert.Equal(2, Assert.Single(r.Candidates).EmployeeId);
        Assert.Contains(r.Excluded, x => x.EmployeeId == 3 && x.Code == ActorResolutionStates.WrongOrganizationScope);
    }

    [Fact]
    public async Task WrongOrganizationScope_IsDiagnosed_WhenNobodyMatches()
    {
        var fx = await NewFx();
        var e2 = await fx.Emp(2, dept: 9, roles: "Reviewer");
        var pos = await fx.Position("P", e2);
        await fx.Resp(positions: new[] { pos }, scope: ActorResponsibilityScopes.Department, scopeValue: "7");
        Assert.Equal(ActorResolutionStates.WrongOrganizationScope, (await fx.Resolve()).State);
    }

    [Fact]
    public async Task ScopeTypeWithoutValue_IsNoConfiguration()
    {
        var fx = await NewFx();
        var e2 = await fx.Emp(2, roles: "Reviewer");
        var pos = await fx.Position("P", e2);
        await fx.Resp(positions: new[] { pos }, scope: ActorResponsibilityScopes.Department);
        Assert.Equal(ActorResolutionStates.NoConfiguration, (await fx.Resolve()).State);
    }

    [Fact]
    public async Task DisciplineScope_AndMaintenanceGroupScope_UseDiscipline()
    {
        var fx = await NewFx();
        var mech = await fx.Emp(2, disc: 11, roles: "Reviewer");
        var elec = await fx.Emp(3, disc: 12, roles: "Reviewer");
        var p1 = await fx.Position("Mech", mech); var p2 = await fx.Position("Elec", elec);
        // the chosen group has no discipline of these persons itself; the group below it has
        fx.Rows.Add(ShippedPersons.MaintenanceGroup, 40, ("discipline", 10), ("parent-group", null), ("is-active", true));
        fx.Rows.Add(ShippedPersons.MaintenanceGroup, 41, ("discipline", 11), ("parent-group", 40), ("is-active", false));

        var resp = await fx.Resp(positions: new[] { p1, p2 }, scope: ActorResponsibilityScopes.Discipline, scopeValue: "12");
        Assert.Equal(3, Assert.Single((await fx.Resolve()).Candidates).EmployeeId);

        resp.ScopeType = "MaintenanceGroup"; resp.ScopeValue = "40";
        await fx.Db.SaveChangesAsync();
        Assert.Equal(2, Assert.Single((await fx.Resolve()).Candidates).EmployeeId);
    }

    [Fact]
    public async Task TeamScope_UsesActiveTeamMembership()
    {
        var fx = await NewFx();
        var member = await fx.Emp(2, roles: "Reviewer");
        var outsider = await fx.Emp(3, roles: "Reviewer");
        var left = await fx.Emp(4, roles: "Reviewer");
        var p = new[] { await fx.Position("A", member), await fx.Position("B", outsider), await fx.Position("C", left) };
        fx.Rows.Add(ShippedPersons.TeamMember, 1, ("team", 5), ("employee", 2), ("is-active", true), ("left-date", null));
        fx.Rows.Add(ShippedPersons.TeamMember, 2, ("team", 5), ("employee", 4), ("is-active", true), ("left-date", DateTime.Now.AddDays(-3)));
        fx.Rows.Add(ShippedPersons.TeamMember, 3, ("team", 6), ("employee", 3), ("is-active", true), ("left-date", null));
        await fx.Resp(positions: p, scope: "Team", scopeValue: "5");
        Assert.Equal(new[] { 2 }, (await fx.Resolve()).Candidates.Select(c => c.EmployeeId).ToArray());
    }

    [Fact]
    public async Task MultipleEligible_Queue_AllSelected_StateMultiple()
    {
        var fx = await NewFx();
        var e2 = await fx.Emp(2, roles: "Reviewer"); var e3 = await fx.Emp(3, roles: "Reviewer");
        await fx.Resp(positions: new[] { await fx.Position("A", e2), await fx.Position("B", e3) });
        var r = await fx.Resolve();
        Assert.Equal(ActorResolutionStates.MultipleEligibleActors, r.State);
        Assert.True(r.IsUsable);
        Assert.Equal(new[] { 2, 3 }, r.SelectedEmployeeIds.OrderBy(x => x).ToArray());
    }

    [Fact]
    public async Task SingleActor_IsDeterministic_ByPositionPriorityThenEmployeeId()
    {
        var fx = await NewFx();
        var e2 = await fx.Emp(2, roles: "Reviewer"); var e3 = await fx.Emp(3, roles: "Reviewer");
        var first = await fx.Position("First priority", e3);
        var second = await fx.Position("Second priority", e2);
        await fx.Resp(strategy: ActorSelectionStrategies.SingleActor, positions: new[] { first, second });

        for (var i = 0; i < 5; i++)
        {
            var r = await fx.Resolve();
            Assert.Equal(3, Assert.Single(r.SelectedEmployeeIds));       // by the priority of the position, not by EmployeeId
            Assert.Equal(2, r.Candidates.Count);                           // both are suitable, one is chosen
        }
    }

    [Fact]
    public async Task SingleActor_TieBreak_IsLowestEmployeeId()
    {
        var fx = await NewFx();
        var e2 = await fx.Emp(2, roles: "Reviewer"); var e3 = await fx.Emp(3, roles: "Reviewer");
        // one position cannot stand twice with one priority; two positions with the same one, by two rows
        var pA = await fx.Position("A", e3); var pB = await fx.Position("B", e2);
        var r = await fx.Resp(strategy: ActorSelectionStrategies.SingleActor, positions: new[] { pA, pB });
        foreach (var p in fx.Db.WorkflowActorResponsibilityPositions) p.Priority = 1;
        await fx.Db.SaveChangesAsync();
        Assert.Equal(2, Assert.Single((await fx.Resolve()).SelectedEmployeeIds));
    }

    // ------------------------------------------------------------------ Commodity

    private static Dictionary<string, string?> Group(int id) => new() { ["CommodityGroup1Id"] = id.ToString() };

    [Fact]
    public async Task CommodityPosition_ResolvesByGroupMapping_AndRejectsOtherGroups()
    {
        var fx = await NewFx();
        var elec = await fx.Emp(2, roles: "Reviewer"); var mech = await fx.Emp(3, roles: "Reviewer");
        var pElec = await fx.Position("Electrical reviewer", elec); var pMech = await fx.Position("Mechanical reviewer", mech);
        var gE = fx.CommodityGroup(); var gM = fx.CommodityGroup();
        fx.Responsible(gE, pElec);
        fx.Responsible(gM, pMech);
        await fx.Resp("CommodityPosition");

        var e = await fx.Resolve(ctx: Group(gE));
        Assert.Equal(2, Assert.Single(e.Candidates).EmployeeId);
        Assert.Contains(e.Excluded, x => x.EmployeeId == 3 && x.Code == "WRONG_COMMODITY_SCOPE");   // tells the reason

        var m = await fx.Resolve(ctx: Group(gM));
        Assert.Equal(3, Assert.Single(m.Candidates).EmployeeId);
    }

    [Fact]
    public async Task CommodityPosition_UnmappedGroup_IsWrongCommodityScope_AndNoMappingsIsNoConfiguration()
    {
        var fx = await NewFx();
        var e2 = await fx.Emp(2, roles: "Reviewer");
        var pos = await fx.Position("Elec", e2);
        var g1 = fx.CommodityGroup(); var g2 = fx.CommodityGroup();
        await fx.Resp("CommodityPosition");

        Assert.Equal(ActorResolutionStates.NoConfiguration, (await fx.Resolve(ctx: Group(g1))).State);

        fx.Responsible(g1, pos);
        Assert.Equal("WRONG_COMMODITY_SCOPE", (await fx.Resolve(ctx: Group(g2))).State);
        Assert.Equal(ActorResolutionStates.NoEligibleActor, (await fx.Resolve(ctx: new Dictionary<string, string?>())).State);   // no commodity in the context
    }

    [Fact]
    public async Task CommodityEmployeeOverride_IsAuditableAndStillSubjectToSoDAndPermission()
    {
        var fx = await NewFx();
        var reviewer = await fx.Emp(2, roles: "Reviewer"); var plain = await fx.Emp(3, roles: "Plain");
        var g = fx.CommodityGroup();
        fx.Permissions.Granted.Add(("Reviewer", "PartCatalogue", "Review"));
        fx.Responsible(g, employee: reviewer, priority: 1);
        fx.Responsible(g, employee: plain, priority: 2);
        fx.Responsible(g, employee: Requester, priority: 3);
        fx.Responsible(g, employee: 99, priority: 4, active: false);
        await fx.Resp("CommodityPosition", perm: "Review");

        var r = await fx.Resolve(ctx: Group(g));
        Assert.Equal(2, Assert.Single(r.Candidates).EmployeeId);
        Assert.Contains(r.Excluded, x => x.EmployeeId == 3 && x.Code == ActorResolutionStates.MissingPermission);
        Assert.Contains(r.Excluded, x => x.EmployeeId == Requester && x.Code == ActorResolutionStates.RequesterOnly);
        Assert.DoesNotContain(r.Excluded, x => x.EmployeeId == 99);   // an inactive row is not seen
    }

    [Fact]
    public async Task CommodityMapping_ValidityWindow_IsRespected()
    {
        var fx = await NewFx();
        var e2 = await fx.Emp(2, roles: "Reviewer");
        var g = fx.CommodityGroup();
        fx.Responsible(g, employee: e2, to: DateTime.Now.AddDays(-1));
        await fx.Resp("CommodityPosition");
        Assert.False((await fx.Resolve(ctx: Group(g))).IsUsable);
    }

    // ------------------------------------------------------------------ Manager chain / pool

    [Fact]
    public async Task ManagerChain_ResolvesDirectAndSuperior_FromPositionHierarchy_NoCeoShortcut()
    {
        var fx = await NewFx();
        await fx.Emp(2, roles: "Reviewer"); await fx.Emp(3, roles: "Reviewer"); await fx.Emp(4, roles: "Reviewer");
        await OrgSeed.ChainAsync(fx.Db, Requester, 2, 3, 4);

        var resp = await fx.Resp(ActorResponsibilityKinds.RequesterManager, level: 1);
        var r1 = await fx.Resolve();
        Assert.Equal(2, Assert.Single(r1.Candidates).EmployeeId);
        Assert.Contains(r1.ResolutionPath, p => p.StartsWith("Primary Position"));
        Assert.Contains(r1.ResolutionPath, p => p.StartsWith("Parent Position"));
        Assert.NotNull(r1.RequesterPositionId); Assert.NotNull(r1.ResolvedPositionId);

        resp.ManagerLevel = 2; await fx.Db.SaveChangesAsync();
        Assert.Equal(3, Assert.Single((await fx.Resolve()).Candidates).EmployeeId);   // Superior = grandparent

        // "CEO" means nothing here: a CEO in the old table has no effect
        fx.InPool(3, "CEO");
        var still = await fx.Resolve();
        Assert.Equal(ActorResolutionStates.Resolved, still.State);
        Assert.Equal(3, Assert.Single(still.Candidates).EmployeeId);
    }

    [Fact]
    public async Task ManagerChain_StructuralProblems_AreOrganizationResolutionRequired_ButMissingSuperiorIsNotApplicable()
    {
        var fx = await NewFx();
        var resp = await fx.Resp(ActorResponsibilityKinds.RequesterManager, level: 1);

        // an employee without a main position: the structure must be completed, no manager is guessed
        var r1 = await fx.Resolve();
        Assert.Equal(ActorResolutionStates.OrganizationResolutionRequired, r1.State);
        Assert.Equal("EMPLOYEE_NO_PRIMARY_POSITION", r1.OrganizationIssue);
        Assert.Empty(r1.Candidates);

        // the direct manager is the root, so level 2 has nobody above: NotApplicable
        await fx.Emp(2, roles: "Reviewer");
        await OrgSeed.ChainAsync(fx.Db, Requester, 2);
        resp.ManagerLevel = 2; await fx.Db.SaveChangesAsync();
        var r2 = await fx.Resolve();
        Assert.Equal(ActorResolutionStates.NotApplicable, r2.State);
        Assert.Equal("NoSuperiorManager", r2.SkipReason);

        // the requester is the root, so level 1 has no manager: the structure must be completed; no skip, no approval by itself
        resp.ManagerLevel = 1; await fx.Db.SaveChangesAsync();
        var r3 = await fx.Resolve(requester: 2);
        Assert.Equal(ActorResolutionStates.OrganizationResolutionRequired, r3.State);
        Assert.Equal("ROOT_POSITION_NO_PARENT", r3.OrganizationIssue);
    }

    [Fact]
    public async Task AssignmentPool_Legacy_MinusRequester_AndEmptyPoolIsNoConfiguration()
    {
        var fx = await NewFx();
        await fx.Resp("AssignmentPool");
        Assert.Equal(ActorResolutionStates.NoConfiguration, (await fx.Resolve()).State);

        await fx.Emp(2, roles: "Reviewer");
        fx.InPool(Requester);
        fx.InPool(2);
        Assert.Equal(2, Assert.Single((await fx.Resolve()).Candidates).EmployeeId);

        fx.Rows.Rows[ShippedPersons.Pool].RemoveAll(r => r["employee"] is 2);
        Assert.Equal(ActorResolutionStates.RequesterOnly, (await fx.Resolve()).State);   // the case of the four reported errors
    }

    // ------------------------------------------------------------------ Data quality

    [Fact]
    public async Task DataQuality_FlagsEmptyPositionsInactiveHoldersAndSinglePersonPools()
    {
        var fx = await NewFx();
        var vacant = await fx.Position("Vacant", null);
        var inactiveHolder = await fx.Position("Held by inactive", await fx.Emp(2, active: false, roles: "Reviewer"));
        fx.Db.WorkflowActorResponsibilities.Add(new WorkflowActorResponsibility { ResponsibilityKey = "A", DisplayName = "A", Kind = ActorResponsibilityKinds.PositionScope });
        var withPos = new WorkflowActorResponsibility { ResponsibilityKey = "B", DisplayName = "B", Kind = ActorResponsibilityKinds.PositionScope };
        withPos.Positions.Add(new WorkflowActorResponsibilityPosition { PositionId = vacant, Priority = 1 });
        withPos.Positions.Add(new WorkflowActorResponsibilityPosition { PositionId = inactiveHolder, Priority = 2 });
        fx.Db.WorkflowActorResponsibilities.Add(withPos);
        fx.Db.WorkflowActorResponsibilities.Add(new WorkflowActorResponsibility { ResponsibilityKey = "C", DisplayName = "C", Kind = "AssignmentPool" });
        fx.Db.WorkflowActorResponsibilities.Add(new WorkflowActorResponsibility { ResponsibilityKey = "D", DisplayName = "D", Kind = "CommodityPosition" });
        fx.InPool(2, "C");
        await fx.Db.SaveChangesAsync();

        var codes = (await fx.Resolver.GetDataQualityAsync()).Select(f => (f.ResponsibilityKey, f.Code)).ToList();
        Assert.Contains(("A", "RESPONSIBILITY_WITHOUT_POSITION"), codes);
        Assert.Contains(("B", "POSITION_WITHOUT_EMPLOYEE"), codes);
        Assert.Contains(("B", "INACTIVE_ASSIGNED_EMPLOYEE"), codes);
        Assert.Contains(("C", "POOL_SINGLE_PERSON"), codes);
        Assert.Contains(("D", "COMMODITY_WITHOUT_RESPONSIBLE"), codes);
    }

    [Fact]
    public async Task EmployeeTransfer_ChangesFutureResolutionWithoutTouchingConfiguration()
    {
        var fx = await NewFx();
        var a = await fx.Emp(2, roles: "Reviewer"); var b = await fx.Emp(3, roles: "Reviewer");
        var pos = await fx.Position("Seat", a);
        await fx.Resp(positions: new[] { pos });
        Assert.Equal(2, Assert.Single((await fx.Resolve()).Candidates).EmployeeId);

        var assignment = await fx.Db.EmployeeAssignments.SingleAsync();
        assignment.IsActive = false; assignment.EndDate = DateTime.Now;
        fx.Db.EmployeeAssignments.Add(new EmployeeAssignment { PositionId = pos, EmployeeId = b, IsActive = true, StartDate = DateTime.Now.AddMinutes(-1) });
        await fx.Db.SaveChangesAsync();

        Assert.Equal(3, Assert.Single((await fx.Resolve()).Candidates).EmployeeId);
    }
}
