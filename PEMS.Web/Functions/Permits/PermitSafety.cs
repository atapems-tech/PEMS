using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;

namespace PEMS.Web.Functions.Permits;

/// <summary>
/// SCRUM-1329 (W3-M): in the named-function home of the module permits: the operations of the area PermitSafety, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-696, 702, 710: the commands of the execution gate, gas test and isolation verification controllers, over the same services.
/// Contract: The permit safety commands of ExecutionGateController, GasTestController and IsolationController.Verify (SCRUM-696, 702, 710, 750) as operations. The three sensitive ones (start work, emergency override, verify an isolation) are run by an action definition that declares <c>stepUp</c> (the security-key confirmation, SCRUM-595); the operation then checks the permit authority eligibility (role, competency, certification) like the old controllers did before the service call. The four required gas readings (O2 in %VOL, LEL in %LEL, H2S and CO in PPM) and one optional other reading are separate arguments.
/// </summary>
public sealed class PermitSafetyFunctions(IExecutionGateService gate, IGasTestService gasTests, IIsolationService isolations, ISimopsService simops, IPermitAuthorityService authority)
{
    // the eligibility (role, competency, certification) is the server-side rule the controllers ran before the service; the security key itself is the stepUp of the action definition
    // SCRUM-1329: the one permit authority check (PermitAuthority, pitfall 7), the same the details page asks for its notices
    private Task<string?> EligibilityErrorAsync(List<string> roles, int? userId, int? employeeId, int permitId, string module, string action)
        => PermitAuthority.RefusalAsync(authority, userId, employeeId, roles, permitId, module, action);

    [PEMS.Application.Common.PemsOperation("ExecutionGate", "StartWork", "ExecutionGate.StartWork")]
    public async Task<(bool Success, string? Error)> StartWorkAsync(List<string> userRoles, int? userId, int? employeeId, int permitId)
    {
        var refused = await EligibilityErrorAsync(userRoles, userId, employeeId, permitId, "ExecutionGate", "StartWork");
        return refused is null ? await gate.StartWorkAsync(permitId, employeeId) : (false, refused);
    }

    [PEMS.Application.Common.PemsOperation("ExecutionGate", "EmergencyOverride", "ExecutionGate.EmergencyOverride")]
    public async Task<(bool Success, string? Error)> EmergencyOverrideAsync(List<string> userRoles, int? userId, int? employeeId, int permitId, string reason)
    {
        var refused = await EligibilityErrorAsync(userRoles, userId, employeeId, permitId, "ExecutionGate", "EmergencyOverride");
        return refused is null ? await gate.EmergencyOverrideAsync(permitId, reason, employeeId, userRoles) : (false, refused);
    }

    [PEMS.Application.Common.PemsOperation("Isolation", "Verify", "LOTO.Verify")]
    public async Task<(bool Success, string? Error)> VerifyIsolationAsync(List<string> userRoles, int? userId, int? employeeId, int isolationPointId, int permitId, string? reason = null)
    {
        var refused = await EligibilityErrorAsync(userRoles, userId, employeeId, permitId, "LOTO", "Verify");
        return refused is null ? await isolations.AdvanceStatusAsync(isolationPointId, "Verified", reason, employeeId) : (false, refused);
    }

    [PEMS.Application.Common.PemsOperation("Simops", "Confirm", "Simops.Confirm")]
    public async Task<(bool Success, string? Error)> ConfirmSimopsAsync(List<string> userRoles, int? userId, int? employeeId, int conflictId, int permitId, string? reason = null)
    {
        var refused = await EligibilityErrorAsync(userRoles, userId, employeeId, permitId, "Simops", "Confirm");
        return refused is null ? await simops.ConfirmAsync(conflictId, permitId, reason, employeeId) : (false, refused);
    }

    [PEMS.Application.Common.PemsOperation("Simops", "Resolve", "Simops.Resolve")]
    public async Task<(bool Success, string? Error)> ResolveSimopsAsync(List<string> userRoles, int? userId, int? employeeId, int conflictId, int permitId, string resolutionNotes)
    {
        var refused = await EligibilityErrorAsync(userRoles, userId, employeeId, permitId, "Simops", "Resolve");
        return refused is null ? await simops.ResolveAsync(conflictId, permitId, resolutionNotes, employeeId) : (false, refused);
    }

    [PEMS.Application.Common.PemsOperation("Simops", "AcceptRisk", "Simops.AcceptRisk")]
    public async Task<(bool Success, string? Error)> AcceptSimopsRiskAsync(List<string> userRoles, int? userId, int? employeeId, int conflictId, int permitId, string justification)
    {
        var refused = await EligibilityErrorAsync(userRoles, userId, employeeId, permitId, "Simops", "AcceptRisk");
        return refused is null ? await simops.AcceptRiskAsync(conflictId, permitId, justification, employeeId) : (false, refused);
    }

    [PEMS.Application.Common.PemsOperation("GasTest", "Create", "GasTest.Create")]
    public async Task<(bool Success, string? Error)> CreateGasTestAsync(int? employeeId, int permitId, string location, DateTime testedAt, string? instrumentTag = null, DateTime? instrumentCalibrationDueDate = null,
        int? equipmentId = null, int? functionalLocationId = null, decimal? o2 = null, decimal? lel = null, decimal? h2s = null, decimal? co = null, decimal? otherValue = null, string? otherUnit = null)
    {
        if (employeeId is not int tester) return (false, "کارمند مرتبط با این کاربر پیدا نشد.");
        var list = new List<GasReadingInputDto>();
        void Add(string parameter, decimal? value, string unit) { if (value.HasValue) list.Add(new GasReadingInputDto { Parameter = parameter, Value = value.Value, Unit = unit }); }
        Add("O2", o2, "%VOL"); Add("LEL", lel, "%LEL"); Add("H2S", h2s, "PPM"); Add("CO", co, "PPM");
        if (otherValue.HasValue && !string.IsNullOrWhiteSpace(otherUnit)) list.Add(new GasReadingInputDto { Parameter = "Other", Value = otherValue.Value, Unit = otherUnit });
        var (success, error, _) = await gasTests.CreateAsync(permitId, location, testedAt, tester, instrumentTag, instrumentCalibrationDueDate, list, equipmentId, functionalLocationId);
        return (success, error);
    }
}
