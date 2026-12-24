using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1348: the default access of the modules, role by role, as the C# seeding gave it before it moved to the permission sets (PermissionService, RoleModuleActionService and the DefaultPermissions of
/// RoleCatalog, written down from that code). A clean install must give exactly these rows. V view, C create, E edit, D delete, A approve, M manual number, H hold, R release hold.
/// </summary>
public sealed class DefaultAccessTests
{
    private const string Before = """
        AIExtraction: DisciplineEngineer=VC, EngineeringManager=VCA, EngineeringSupervisor=VCA, MaintenanceEngineer=VCA, Viewer=V
        Barcode: EngineeringManager=VCDA, MaintenanceEngineer=VCDA, Viewer=V, WH.Manager=V, WH.Storekeeper=VC
        Correspondence: ContractManager=VCE, DisciplineEngineer=VC, DocumentController=VCEAM, EngineeringManager=VCEAM, EngineeringSupervisor=VCE
        Crew: EngineeringManager=VCE, EngineeringSupervisor=VCE, MaintenanceEngineer=VCE, Viewer=V
        CriticalityAssessment: EngineeringManager=VCEA, EngineeringSupervisor=VCEA, MaintenanceEngineer=VCE, Viewer=V
        EquipmentCriticality: EngineeringManager=VC, EngineeringSupervisor=VC, MaintenanceEngineer=VC, QAManager=VC, Viewer=V
        IRN: EngineeringManager=VC, MaintenanceEngineer=VC, PRC.Buyer=V, QAManager=VEA, Viewer=V, WH.Manager=VE, WH.Storekeeper=VCE
        Inspection: EngineeringManager=VCDA, EngineeringSupervisor=VCA, MaintenanceEngineer=VC, QAManager=VC, Viewer=V
        InventoryMasterData: EngineeringManager=VCE, EngineeringSupervisor=VCE, MaintenanceEngineer=VCE, Viewer=V, WH.Manager=VE, WH.Storekeeper=VCE
        JobPlan: EngineeringManager=VCE, EngineeringSupervisor=VCE, MaintenanceEngineer=VCE, Viewer=V
        MaintenanceHistoryImport: EngineeringManager=VCDA, MaintenanceEngineer=VCDA, Viewer=V
        MaintenanceMasterData: EngineeringManager=VCE, EngineeringSupervisor=VCE, MaintenanceEngineer=VCE, Viewer=V
        MaintenancePlan: EngineeringManager=VCE, EngineeringSupervisor=VCE, MaintenanceEngineer=VCE, Viewer=V
        MaintenanceStrategy: EngineeringManager=VCEA, EngineeringSupervisor=VCEA, MaintenanceEngineer=VCE, Viewer=V
        MaterialItem: EngineeringManager=VCE, EngineeringSupervisor=VCE, MaintenanceEngineer=VCE, Viewer=V, WH.Manager=VE, WH.Storekeeper=VCE
        MaterialRequisition: DisciplineEngineer=VCE, EngineeringManager=VCEA, PRC.Buyer=VCE, PRC.Manager=VE
        MrsImport: EngineeringManager=VCDA, MaintenanceEngineer=VCDA, Viewer=V
        PreProcurement: PRC.Buyer=VE, PRC.Manager=VEA
        ProcurementPackage: ContractManager=VCEA, DisciplineEngineer=VCE, EngineeringManager=VA, PRC.Buyer=V, PRC.Manager=V, Viewer=V
        Production: EngineeringManager=VCEDAHR, MaintenanceEngineer=VCEHR, QAManager=VA, Viewer=V
        PurchaseOrder: ContractManager=VCE, PRC.Buyer=VCE, PRC.Manager=VA, Viewer=V
        RCMFMEA: EngineeringManager=VCEA, EngineeringSupervisor=VCEA, MaintenanceEngineer=VCE, Viewer=V
        Relationship: DisciplineEngineer=VCA, DocumentController=VC, EngineeringManager=VCA, EngineeringSupervisor=VCA, MaintenanceEngineer=VCA, Viewer=V
        Reliability: EngineeringManager=VCEA, EngineeringSupervisor=VCEA, MaintenanceEngineer=VCE, Viewer=V
        Setup: EngineeringManager=V
        StoreRequisition: EngineeringManager=VCDA, EngineeringSupervisor=VCA, MaintenanceEngineer=VC, Viewer=V, WH.Manager=VA, WH.Storekeeper=VCE
        TableExtraction: DisciplineEngineer=VCA, EngineeringManager=VCA, EngineeringSupervisor=VCA, MaintenanceEngineer=VCA, Viewer=V
        Tender: ContractManager=VCEA, DisciplineEngineer=VCE, EngineeringManager=VE, Finance=VE, QAManager=VE, Viewer=V
        Vendors: ContractManager=VCE
        WorkRequest: DisciplineEngineer=VC, EngineeringManager=VCDA, EngineeringSupervisor=VCA, MaintenanceEngineer=VC, Viewer=V
        """;

    private const string ActionsBefore = """
        ExecutionGate: EngineeringManager=StartWork+View, EngineeringSupervisor=StartWork+View, MaintenanceEngineer=View, QAManager=View, Viewer=View
        GasTest: EngineeringManager=Create+Invalidate+View, EngineeringSupervisor=Create+Invalidate+View, MaintenanceEngineer=Create+View, QAManager=View, Viewer=View
        LOTO: EngineeringManager=Cancel+Create+Deisolate+Isolate+Verify+View, EngineeringSupervisor=Cancel+Create+Deisolate+Isolate+Verify+View, MaintenanceEngineer=Cancel+Create+Deisolate+Isolate+View, QAManager=View, Viewer=View
        Permit: EngineeringManager=Approve+Cancel+Close+Create+Edit+Issue+Reject+Resume+Revoke+Submit+Suspend+View, EngineeringSupervisor=Approve+Cancel+Create+Edit+Issue+Reject+Resume+Submit+Suspend+View, MaintenanceEngineer=Approve+Cancel+Create+Edit+Reject+Submit+View, QAManager=Approve+Reject+View, Viewer=View
        ShiftHandover: EngineeringManager=Acknowledge+Complete+Create+Prepare+View, EngineeringSupervisor=Acknowledge+Complete+Create+Prepare+View, MaintenanceEngineer=Acknowledge+Complete+Create+Prepare+View, QAManager=View, Viewer=View
        Simops: EngineeringManager=AcceptRisk+Confirm+Create+Resolve+View, EngineeringSupervisor=AcceptRisk+Confirm+Create+Resolve+View, MaintenanceEngineer=Create+View, QAManager=View, Viewer=View
        StoreRequisition: EngineeringManager=Approve+Cancel+Close+CloseShort+Create+Issue+Reject+Reserve+SetApprovedQuantity+Submit+View, EngineeringSupervisor=Approve+Cancel+Close+CloseShort+Create+Issue+Reject+Reserve+SetApprovedQuantity+Submit+View, MaintenanceEngineer=Create+Submit+View, Viewer=View, WH.Manager=Approve+Cancel+Close+CloseShort+Create+Issue+Reject+Reserve+SetApprovedQuantity+Submit+View, WH.Storekeeper=Close+Create+Issue+Reserve+Submit+View
        """;

    private static readonly (string Letter, Func<RolePermission, bool> On)[] Letters =
    [
        ("V", r => r.CanView), ("C", r => r.CanCreate), ("E", r => r.CanEdit), ("D", r => r.CanDelete), ("A", r => r.CanApprove), ("M", r => r.CanManualNumber), ("H", r => r.CanHold), ("R", r => r.CanReleaseHold),
    ];

    private static string[] Lines(string text) => text.ReplaceLineEndings("\n").Split('\n');

    private static PEMS.Persistence.Context.PEMSDbContext Db() => PemsDbContextFactory.CreateInMemory("default-access-" + Guid.NewGuid());

    [Fact]
    public async Task A_clean_install_gives_every_role_the_rows_of_the_old_seeding()
    {
        var db = Db();
        await ShippedPermissionSets.ApplyAsync(db);   // every shipped set, as the start does
        var modules = Lines(Before).Select(l => l.Split(':')[0]).ToHashSet();
        var rows = (await db.RolePermissions.ToListAsync()).Where(r => modules.Contains(r.ModuleName)).ToList();
        Assert.DoesNotContain(rows, r => r.CanFreeze || r.CanUnfreeze);
        Assert.Equal(Lines(Before), rows.GroupBy(r => r.ModuleName).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => g.Key + ": " + string.Join(", ", g.OrderBy(r => r.RoleName, StringComparer.Ordinal).Select(r => r.RoleName + "=" + string.Concat(Letters.Where(l => l.On(r)).Select(l => l.Letter))))));
        Assert.Equal(Lines(ActionsBefore), (await db.RoleModuleActions.ToListAsync()).GroupBy(a => a.Module).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => g.Key + ": " + string.Join(", ", g.GroupBy(a => a.RoleName).OrderBy(r => r.Key, StringComparer.Ordinal).Select(r => r.Key + "=" + string.Join("+", r.Select(a => a.Action).Order(StringComparer.Ordinal))))));

        var count = (await db.RolePermissions.CountAsync(), await db.RoleModuleActions.CountAsync());
        await ShippedPermissionSets.ApplyAsync(db);
        Assert.Equal(count, (await db.RolePermissions.CountAsync(), await db.RoleModuleActions.CountAsync()));   // a second start adds nothing
    }

    [Fact]
    public async Task A_module_or_a_role_from_before_gets_no_row_that_is_for_a_new_one()
    {
        var db = Db();
        db.RolePermissions.Add(new RolePermission { RoleName = "Finance", ModuleName = "WorkRequest", CanView = true });
        db.RoleModuleActions.Add(new RoleModuleAction { RoleName = "Finance", Module = "Permit", Action = "View" });
        db.Roles.Add(new PEMS.Persistence.Identity.ApplicationRole("WH.Storekeeper") { NormalizedName = "WH.STOREKEEPER" });
        await db.SaveChangesAsync();
        await ShippedPermissionSets.ApplyAsync(db);
        Assert.Equal(1, await db.RolePermissions.CountAsync(r => r.ModuleName == "WorkRequest"));                   // only: new-module
        Assert.Equal(1, await db.RoleModuleActions.CountAsync(a => a.Module == "Permit"));
        Assert.False(await db.RolePermissions.AnyAsync(r => r.RoleName == "WH.Storekeeper"));                       // only: new-role
        Assert.True(await db.RolePermissions.AnyAsync(r => r.RoleName == "WH.Manager" && r.ModuleName == "IRN"));
        Assert.True(await db.RolePermissions.AnyAsync(r => r.RoleName == "PRC.Buyer" && r.ModuleName == "PurchaseOrder"));   // a plain row reaches every role without one
    }

    [Theory]
    [InlineData("\"matrix\": [ { \"role\": \"Viewer\", \"module\": \"Task\", \"only\": \"later\" } ]", "/matrix/0/only")]
    [InlineData("\"actions\": [ { \"module\": \"Task\", \"actions\": [\"View\"] } ]", "/actions/0/roles")]
    [InlineData("\"actions\": [ { \"module\": \"Task\", \"flag\": \"view\", \"roles\": [\"Viewer\"], \"actions\": [\"View\"] } ]", "/actions/0/roles")]
    [InlineData("\"actions\": [ { \"module\": \"Task\", \"roles\": [\"Viewer\"] } ]", "/actions/0/actions")]
    [InlineData("\"matrix\": [ { \"role\": \"Viewer\", \"module\": \"Task\" } ], \"viewWithAny\": \"Task\"", "/viewWithAny")]
    public void A_wrong_default_row_is_refused(string section, string pointer)
        => Assert.Contains(new PermissionSetKind().Validate("{ \"module\": \"Task\", " + section + " }", new DefinitionLimits()), e => e.Pointer == pointer);
}
