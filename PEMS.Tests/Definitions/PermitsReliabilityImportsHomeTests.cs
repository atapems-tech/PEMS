using PEMS.Application.Common;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Web.Definitions;
using PEMS.Web.Functions.Permits;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1329 (W3-M): the operations of the permit, reliability and import areas run from the named-function home with the model, action and permission each had
/// (an operation that had no permission keeps none: it checks in its own code, like before), and the permit authority is one check for the command and the page.
/// </summary>
public class PermitsReliabilityImportsHomeTests
{
    public static TheoryData<string, string, string?> Operations => new()
    {
        { "PermitPage", "List", "Permit.View" },
        { "PermitPage", "TypeChoices", "Permit.Create" },
        { "PermitPage", "LocationChoices", "Permit.Create" },
        { "PermitPage", "ReceiverChoices", "Permit.Create" },
        { "PermitPage", "Create", "Permit.Create" },
        { "PermitPage", "AdvanceStatus", null },
        { "PermitPage", "RespondApproval", null },
        { "PermitPage", "Close", "Permit.Close" },
        { "PermitDetails", "Head", "Permit.View" },
        { "PermitDetails", "Approval", "Permit.View" },
        { "PermitDetails", "ApprovalHistory", "Permit.View" },
        { "PermitDetails", "Isolation", "Permit.View" },
        { "PermitDetails", "GasTests", "Permit.View" },
        { "PermitDetails", "SimopsConflicts", "Permit.View" },
        { "PermitDetails", "SimopsCandidates", "Permit.View" },
        { "PermitDetails", "CandidateWorkOrders", "Permit.View" },
        { "PermitDetails", "Handovers", "Permit.View" },
        { "PermitDetails", "GateChecks", "Permit.View" },
        { "PermitDetails", "GateDecisions", "Permit.View" },
        { "ExecutionGate", "StartWork", "ExecutionGate.StartWork" },
        { "ExecutionGate", "EmergencyOverride", "ExecutionGate.EmergencyOverride" },
        { "Isolation", "Verify", "LOTO.Verify" },
        { "Simops", "Confirm", "Simops.Confirm" },
        { "Simops", "Resolve", "Simops.Resolve" },
        { "Simops", "AcceptRisk", "Simops.AcceptRisk" },
        { "GasTest", "Create", "GasTest.Create" },
        { "Reliability", "GenerateRcmEvidence", "Reliability.Edit" },
        { "Reliability", "ReviewRcmRecommendation", "Reliability.Approve" },
        { "Reliability", "CreateConditionMonitoringPoint", "Reliability.Edit" },
        { "Reliability", "RecordConditionReading", "Reliability.Edit" },
        { "Reliability", "MarkRequiresEngineeringReview", "Reliability.Edit" },
        { "Reliability", "AssignEvaluationProfile", "Reliability.Edit" },
        { "Reliability", "CreateCbmStrategy", "Reliability.Edit" },
        { "Reliability", "GenerateAiInsights", "Reliability.Edit" },
        { "Reliability", "ReviewAiInsight", "Reliability.Approve" },
        { "ConditionReadingImport", "Batches", "ConditionReadingImport.View" },
        { "ConditionReadingImport", "Batch", "ConditionReadingImport.View" },
        { "ConditionReadingImport", "Rows", "ConditionReadingImport.View" },
        { "ConditionReadingImport", "Upload", "ConditionReadingImport.Create" },
        { "ConditionReadingImport", "Commit", "ConditionReadingImport.Approve" },
        { "MaintenanceHistoryImport", "Batches", "MaintenanceHistoryImport.View" },
        { "MaintenanceHistoryImport", "Batch", "MaintenanceHistoryImport.View" },
        { "MaintenanceHistoryImport", "Rows", "MaintenanceHistoryImport.View" },
        { "MaintenanceHistoryImport", "Upload", "MaintenanceHistoryImport.Create" },
        { "MaintenanceHistoryImport", "Commit", "MaintenanceHistoryImport.Approve" },
        { "EquipmentImport", "ToggleRow", "EquipmentImport.Create" },
        { "EquipmentImport", "Commit", "EquipmentImport.Approve" },
        { "EquipmentImport", "Discard", "EquipmentImport.Delete" },
        { "EquipmentImport", "Batches", "EquipmentImport.View" },
        { "EquipmentImport", "Batch", "EquipmentImport.View" },
        { "EquipmentImport", "Rows", "EquipmentImport.View" },
        { "EquipmentImport", "ProjectOptions", "EquipmentImport.View" },
        { "EquipmentImport", "Upload", "EquipmentImport.Create" },
        { "EquipmentTagScan", "Scan", "EquipmentImport.Create" },
        { "EquipmentTagScan", "Candidates", "EquipmentImport.Create" },
        { "EquipmentTagScan", "Create", "EquipmentImport.Approve" },
        { "EquipmentTagScan", "Projects", "EquipmentImport.Create" },
        { "EquipmentTagScan", "Disciplines", "EquipmentImport.Create" },
    };

    [Theory]
    [MemberData(nameof(Operations))]
    public void SCRUM_1329_each_operation_of_the_lane_runs_on_the_home_with_the_permission_it_had(string model, string action, string? permission)
    {
        var operation = OperationCatalog.Scan(typeof(PemsOperationAttribute).Assembly).Get(model, action);

        Assert.NotNull(operation);
        Assert.Equal(permission, operation!.Permission);
        Assert.StartsWith(EngineRegistrations.FunctionNamespace + ".", operation.ServiceType.Namespace);
        Assert.False(operation.ServiceType.IsInterface);
    }

    private sealed class FakeAuthority(ExecutionGateResultDto answer) : IPermitAuthorityService
    {
        public List<(int UserId, string Module, string Action)> Asked { get; } = [];

        public Task<ExecutionGateResultDto> EvaluateApproverEligibilityAsync(int userId, int? actorEmployeeId, IReadOnlyList<string> actorRoles, int permitId, string module, string action)
        {
            Asked.Add((userId, module, action));
            return Task.FromResult(answer);
        }

        public Task<(bool Success, string? Error)> AuthorizeSensitiveActionAsync(int userId, int? actorEmployeeId, IReadOnlyList<string> actorRoles, int permitId, string module, string action,
            string? approvalStage, string? webAuthnAssertionJson, string? webAuthnOptionsJson) => throw new NotSupportedException();
    }

    private static ExecutionGateResultDto Blocked() => new()
    {
        Result = "Blocked",
        Checks = [new() { Name = "Role", Passed = true, Detail = "ok" }, new() { Name = "Certification", Passed = false, Detail = "Gas tester certificate expired" }, new() { Name = "Competency", Passed = false, Detail = "" }]
    };

    [Fact]
    public async Task SCRUM_1329_a_blocked_actor_is_refused_by_the_command_and_told_on_the_page_from_the_same_check()
    {
        var authority = new FakeAuthority(Blocked());

        var refusal = await PermitAuthority.RefusalAsync(authority, null, 7, ["PermitIssuer"], 5, "Permit", "Approve");
        var notice = await PermitAuthority.NoticeAsync(authority, 3, 7, ["PermitIssuer"], 5, "Permit", "Approve");

        Assert.Equal("Certification: Gas tester certificate expired | Competency", refusal);
        Assert.Equal("Gas tester certificate expired; ", notice);
        Assert.Equal(new[] { (0, "Permit", "Approve"), (3, "Permit", "Approve") }, authority.Asked);
    }

    [Fact]
    public async Task SCRUM_1329_an_eligible_actor_has_no_refusal_and_no_notice()
    {
        var authority = new FakeAuthority(new ExecutionGateResultDto { Result = "Eligible" });

        Assert.Null(await PermitAuthority.RefusalAsync(authority, 1, 7, ["PermitIssuer"], 5, "Simops", "Confirm"));
        Assert.Null(await PermitAuthority.NoticeAsync(authority, 1, 7, ["PermitIssuer"], 5, "Simops", "Confirm"));
    }

    [Fact]
    public async Task SCRUM_1329_a_blocked_actor_without_a_failed_check_gets_the_general_refusal()
    {
        var authority = new FakeAuthority(new ExecutionGateResultDto { Result = "Blocked" });

        Assert.Equal("The permit authority rules do not allow this action.", await PermitAuthority.RefusalAsync(authority, 1, 7, ["PermitIssuer"], 5, "Permit", "Close"));
    }

    [Fact]
    public async Task SCRUM_1329_start_work_is_refused_by_the_permit_authority_before_the_gate_runs()
    {
        var authority = new FakeAuthority(Blocked());
        var safety = new PermitSafetyFunctions(null!, null!, null!, null!, authority);   // the gate is not reached: a refusal never calls it

        var (success, error) = await safety.StartWorkAsync(["PermitReceiver"], 2, 7, 5);

        Assert.False(success);
        Assert.Equal("Certification: Gas tester certificate expired | Competency", error);
        Assert.Equal(new[] { (2, "ExecutionGate", "StartWork") }, authority.Asked);
    }
}
