using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1348, SCRUM-1491: the default access of the modules, role by role, written down from the matrix rows, action rows and grants the start gave before the rights moved to one store.
/// A clean install must give exactly these rights. V view, C create, E edit, D delete, A approve, M manual number, F freeze, U unfreeze, H hold, R release hold; + names any other action.
/// </summary>
public sealed class DefaultAccessTests
{
    private const string Before = """
        AIExtraction: DisciplineEngineer=VC, EngineeringManager=VCA, EngineeringSupervisor=VCA, MaintenanceEngineer=VCA, Viewer=V
        Barcode: EngineeringManager=VCDA, MaintenanceEngineer=VCDA, Viewer=V, WH.Manager=V, WH.Storekeeper=VC
        Contracts: ContractManager=VCEA, EngineeringManager=VA, Finance=VE, HSE=VE, Legal=VE, QAManager=VE
        Correspondence: ContractManager=VCE, DisciplineEngineer=VC, DocumentController=VCEAM, EngineeringManager=VCEAM, EngineeringSupervisor=VCE
        Crew: EngineeringManager=VCE, EngineeringSupervisor=VCE, MaintenanceEngineer=VCE, Viewer=V
        CriticalityAssessment: EngineeringManager=VCEA, EngineeringSupervisor=VCEA, MaintenanceEngineer=VCE, Viewer=V
        DisciplineMaster: EngineeringManager=VCE
        DisciplineWorkspace: DisciplineEngineer=VCE, DocumentController=V, EngineeringManager=VCE, EngineeringSupervisor=VCE, Viewer=V
        EngineeringDocuments: DisciplineEngineer=VCEH, DocumentController=VCEMFUHR+ViewAllDisciplines, EngineeringManager=VCEDAMFUHR+ApproveAllDisciplines+ViewAllDisciplines, EngineeringSupervisor=VCEAHR+ViewAllDisciplines, Viewer=V
        Equipment: MaintenanceEngineer=VCE
        EquipmentCriticality: EngineeringManager=VC, EngineeringSupervisor=VC, MaintenanceEngineer=VC, QAManager=VC, Viewer=V
        EquipmentFunctionalLocationAssignment: EngineeringManager=VCDA, MaintenanceEngineer=VCDA, Viewer=V
        EquipmentImport: EngineeringManager=VCDA, MaintenanceEngineer=VCDA, Viewer=V
        ExecutionGate: EngineeringManager=V+StartWork, EngineeringSupervisor=V+StartWork, MaintenanceEngineer=V, QAManager=V, Viewer=V
        FunctionalLocation: DisciplineEngineer=V, EngineeringManager=VCE, EngineeringSupervisor=VCE, MaintenanceEngineer=VCE, Viewer=V
        FunctionalLocationImport: EngineeringManager=VCDA, MaintenanceEngineer=VCDA, Viewer=V
        GasTest: EngineeringManager=VC+Invalidate, EngineeringSupervisor=VC+Invalidate, MaintenanceEngineer=VC, QAManager=V, Viewer=V
        IRN: EngineeringManager=VC, MaintenanceEngineer=VC, PRC.Buyer=V, QAManager=VEA, Viewer=V, WH.Manager=VE, WH.Storekeeper=VCE
        Inspection: EngineeringManager=VCDA, EngineeringSupervisor=VCA, MaintenanceEngineer=VC, QAManager=VC, Viewer=V
        InventoryMasterData: EngineeringManager=VCE, EngineeringSupervisor=VCE, MaintenanceEngineer=VCE, Viewer=V, WH.Manager=VE, WH.Storekeeper=VCE
        JobPlan: EngineeringManager=VCE, EngineeringSupervisor=VCE, MaintenanceEngineer=VCE, Viewer=V
        LOTO: EngineeringManager=VC+Cancel+Deisolate+Isolate+Verify, EngineeringSupervisor=VC+Cancel+Deisolate+Isolate+Verify, MaintenanceEngineer=VC+Cancel+Deisolate+Isolate, QAManager=V, Viewer=V
        MDRImport: DocumentController=VCDA, EngineeringManager=VCDA, Viewer=V
        MaintenanceHistoryImport: EngineeringManager=VCDA, MaintenanceEngineer=VCDA, Viewer=V
        MaintenanceMasterData: EngineeringManager=VCE, EngineeringSupervisor=VCE, MaintenanceEngineer=VCE, Viewer=V
        MaintenancePlan: EngineeringManager=VCE, EngineeringSupervisor=VCE, MaintenanceEngineer=VCE, Viewer=V
        MaintenanceStrategy: EngineeringManager=VCEA, EngineeringSupervisor=VCEA, MaintenanceEngineer=VCE, Viewer=V
        MaterialItem: EngineeringManager=VCE, EngineeringSupervisor=VCE, MaintenanceEngineer=VCE, Viewer=V, WH.Manager=VE, WH.Storekeeper=VCE
        MaterialRequisition: DisciplineEngineer=VCE, EngineeringManager=VCEA, PRC.Buyer=VCE, PRC.Manager=VE
        MrsImport: EngineeringManager=VCDA, MaintenanceEngineer=VCDA, Viewer=V
        OCRProcessing: DocumentController=VC, EngineeringManager=VC
        Permit: EngineeringManager=VCEA+Cancel+Close+Issue+Reject+Resume+Revoke+Submit+Suspend, EngineeringSupervisor=VCEA+Cancel+Issue+Reject+Resume+Submit+Suspend, MaintenanceEngineer=VCEA+Cancel+Reject+Submit, QAManager=VA+Reject, Viewer=V
        PreProcurement: PRC.Buyer=VE, PRC.Manager=VEA
        ProcurementPackage: ContractManager=VCEA, DisciplineEngineer=VCE, EngineeringManager=VA, PRC.Buyer=V, PRC.Manager=V, Viewer=V
        Production: EngineeringManager=VCEDAHR, MaintenanceEngineer=VCEHR, QAManager=VA, Viewer=V
        PurchaseOrder: ContractManager=VCE, PRC.Buyer=VCE, PRC.Manager=VA, Viewer=V
        RCMFMEA: EngineeringManager=VCEA, EngineeringSupervisor=VCEA, MaintenanceEngineer=VCE, Viewer=V
        Relationship: DisciplineEngineer=VCA, DocumentController=VC, EngineeringManager=VCA, EngineeringSupervisor=VCA, MaintenanceEngineer=VCA, Viewer=V
        Reliability: EngineeringManager=VCEA, EngineeringSupervisor=VCEA, MaintenanceEngineer=VCE, Viewer=V
        ReplenishmentRecommendation: WH.Manager=VCE
        Setup: EngineeringManager=V
        ShiftHandover: EngineeringManager=VC+Acknowledge+Complete+Prepare, EngineeringSupervisor=VC+Acknowledge+Complete+Prepare, MaintenanceEngineer=VC+Acknowledge+Complete+Prepare, QAManager=V, Viewer=V
        Simops: EngineeringManager=VC+AcceptRisk+Confirm+Resolve, EngineeringSupervisor=VC+AcceptRisk+Confirm+Resolve, MaintenanceEngineer=VC, QAManager=V, Viewer=V
        StoreRequisition: EngineeringManager=VCDA+Cancel+Close+CloseShort+Issue+Reject+Reserve+SetApprovedQuantity+Submit, EngineeringSupervisor=VCA+Cancel+Close+CloseShort+Issue+Reject+Reserve+SetApprovedQuantity+Submit, MaintenanceEngineer=VC+Submit, Viewer=V, WH.Manager=VCA+Cancel+Close+CloseShort+Issue+Reject+Reserve+SetApprovedQuantity+Submit, WH.Storekeeper=VCE+Close+Issue+Reserve+Submit
        TableExtraction: DisciplineEngineer=VCA, EngineeringManager=VCA, EngineeringSupervisor=VCA, MaintenanceEngineer=VCA, Viewer=V
        Task: ContractManager=VCE, DisciplineEngineer=VCE, DocumentController=VCE, EngineeringManager=VCE, EngineeringSupervisor=VCE, MaintenanceEngineer=VCE, QAManager=VCE, Viewer=VCE
        Team: DisciplineEngineer=V, EngineeringManager=VCE, EngineeringSupervisor=VCE, MaintenanceEngineer=VCE, Viewer=V
        Tender: ContractManager=VCEA, DisciplineEngineer=VCE, EngineeringManager=VE, Finance=VE, QAManager=VE, Viewer=V
        Transmittal: DisciplineEngineer=VC, DocumentController=VCEDA, EngineeringManager=VCEDA, EngineeringSupervisor=VCEA, Viewer=V
        VDR: DisciplineEngineer=VEAH, DocumentController=VCEHR, EngineeringManager=VCEDAHR, EngineeringSupervisor=VHR, Viewer=V
        Vendors: ContractManager=VCE
        WorkOrder: DisciplineEngineer=V+Verify, EngineeringManager=V+FinalApprove, EngineeringSupervisor=V+FinalApprove, MNT.DisciplineHead=VCEH+Assign+CorrectActuals+Execute+FinalApprove+Start+Verify, MNT.Expert=VE+Execute+Start, MNT.Manager=VA+CancelExecution+CancelPreIssue+FinalApprove+Reject+Reopen, MNT.PlanningExpert=VC+Plan+Prepare, MNT.PlanningHead=VC+CancelPreIssue+Plan+Prepare+Reject, MNT.SeniorExpert=VE+Execute+Start+Verify, MaintenanceEngineer=VE, OPS.IssueAuthority=V+FinalApprove+Issue+Verify, Viewer=V
        WorkRequest: DisciplineEngineer=VC, EngineeringManager=VCDA, EngineeringSupervisor=VCA, MaintenanceEngineer=VC, Viewer=V
        """;

    private const string Letters = "VCEDAMFUHR";   // of Permission.Standard, in its order

    private static string[] Lines(string text) => text.ReplaceLineEndings("\n").Split('\n');

    private static string Short(IEnumerable<string> actions)
    {
        var held = actions.ToHashSet();
        return string.Concat(Permission.Standard.Zip(Letters).Where(a => held.Contains(a.First)).Select(a => a.Second))
            + string.Concat(held.Except(Permission.Standard).Order(StringComparer.Ordinal).Select(a => "+" + a));
    }

    private static PEMS.Persistence.Context.PEMSDbContext Db() => PemsDbContextFactory.CreateInMemory("default-access-" + Guid.NewGuid());

    [Fact]
    public async Task A_clean_install_gives_every_role_the_rights_of_the_three_stores_before()
    {
        await using var db = Db();
        await ShippedPermissionSets.ApplyAsync(db);   // every shipped set, as the start does
        var rows = await StoredRights.RowsAsync(db, Lines(Before).Select(l => l.Split(':')[0]).ToArray());
        Assert.All(rows, r => Assert.True(r.Held));
        Assert.Equal(Lines(Before), rows.GroupBy(r => r.Resource).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => g.Key + ": "
            + string.Join(", ", g.GroupBy(r => r.Role).OrderBy(r => r.Key, StringComparer.Ordinal).Select(r => r.Key + "=" + Short(r.Select(x => x.Action))))));

        var all = await StoredRights.RowsAsync(db);
        await ShippedPermissionSets.ApplyAsync(db);
        Assert.Equal(all, await StoredRights.RowsAsync(db));   // a second start adds nothing
    }

    /// <summary>What an administrator switched off stays off at every later install; the roles beside it get their defaults.</summary>
    [Theory]
    [InlineData("Viewer", "WorkRequest.View")]
    [InlineData("WH.Storekeeper", "StoreRequisition.Edit")]
    [InlineData("DocumentController", "EngineeringDocuments.Create")]
    [InlineData("PRC.Manager", "PurchaseOrder.Approve")]
    [InlineData("EngineeringManager", "Permit.Approve")]
    public async Task A_right_that_was_switched_off_stays_off(string role, string right)
    {
        await using var db = Db();
        await ShippedPermissionSets.ApplyAsync(db);
        var before = await StoredRights.RowsAsync(db);
        await StoredRights.SetAsync(db, role, held: false, right);
        for (var start = 0; start < 2; start++) await ShippedPermissionSets.ApplyAsync(db);
        var after = await StoredRights.RowsAsync(db);
        var off = Assert.Single(after, r => !r.Held);
        Assert.Equal((role, right), (off.Role, off.Resource + "." + off.Action));
        Assert.Equal(before.Count, after.Count);
    }

    [Fact]
    public async Task A_right_the_defaults_do_not_name_is_not_touched()
    {
        await using var db = Db();
        await StoredRights.SetAsync(db, "HSE", held: true, "WorkRequest.Edit");
        await StoredRights.SetAsync(db, "HSE", held: false, "IRN.View");
        await ShippedPermissionSets.ApplyAsync(db);
        Assert.Equal(["Edit"], await StoredRights.HeldAsync(db, "HSE", "WorkRequest"));
        Assert.Empty(await StoredRights.HeldAsync(db, "HSE", "IRN"));
    }

    [Theory]
    [InlineData("\"resources\": [\"task\"]", "/resources")]
    [InlineData("\"resources\": [\"Task\"], \"grants\": [ { \"permission\": \"Crew.View\", \"roles\": [\"Viewer\"] } ]", "/grants/0/permission")]
    public void A_wrong_default_row_is_refused(string section, string pointer)
        => Assert.Contains(new PermissionSetPart().Validate("{ \"module\": \"Task\", " + section + " }", new DefinitionLimits()), e => e.Pointer == pointer);
}
