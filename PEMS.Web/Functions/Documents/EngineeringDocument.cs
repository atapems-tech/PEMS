using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Web.Services;

namespace PEMS.Web.Functions.Documents;

/// <summary>
/// SCRUM-1330 (W3-D): in the named-function home of the module documents: the operations of the area EngineeringDocument, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-690: the lifecycle commands of EngineeringDocumentsController (same status rules, same messages, same services).
/// Contract: SCRUM-690: the lifecycle commands of the engineering document details page as operations (freeze, hold, the review and approval steps, the issue, the client response and the comment action). Each keeps the status rule and the messages of EngineeringDocumentsController; the module permission is the floor of the operation, and the separation-of-duties guard of the approval is the <c>guard</c> of the action definition. The actor (employee, discipline, roles, address, browser) comes from the context of the signed-in user. The list, the details page, create, edit, delete, the attachments and the new revision stay on the controller until the form engine can express them.
/// </summary>
public sealed class EngineeringDocumentFunctions(PEMSDbContext context, IDocumentWorkflowService workflow, IAccessControlService access)
{
    private const string NotFound = "Document not found.";

    private Task<PEMS.Domain.Entities.EngineeringDocument?> DocumentAsync(int id) => context.EngineeringDocuments.FirstOrDefaultAsync(x => x.DocumentId == id);

    // the old actions showed the text of any exception of the workflow service as the error
    private static async Task<(bool Success, string? Error)> RunAsync(Func<Task> run)
    {
        try { await run(); return (true, null); }
        catch (Exception ex) { return (false, ex.Message); }
    }

    /// <summary>Only a Draft or a Rejected document goes to review.</summary>
    [PEMS.Application.Common.PemsOperation("EngineeringDocument", "Submit")]
    public async Task<(bool Success, string? Error)> SubmitAsync(int id, string? comment, List<int>? idcDisciplineIds, int? actorEmployeeId, List<string> actorRoles, string? ipAddress, string? userAgent)
    {
        var document = await DocumentAsync(id);
        if (document == null) return (false, NotFound);
        if (document.Status != "Draft" && document.Status != "Rejected") return (false, "Document cannot be submitted in current status");
        return await RunAsync(() => workflow.SubmitAsync(id, comment, actorEmployeeId, actorRoles, idcDisciplineIds, ipAddress, userAgent));
    }

    /// <summary>Only a Submitted document is checked.</summary>
    [PEMS.Application.Common.PemsOperation("EngineeringDocument", "Check")]
    public async Task<(bool Success, string? Error)> CheckAsync(int id, string? comment, int? actorEmployeeId, List<string> actorRoles, string? ipAddress, string? userAgent)
    {
        var document = await DocumentAsync(id);
        if (document == null) return (false, NotFound);
        if (document.Status != "Submitted") return (false, "Only submitted documents can be checked");
        return await RunAsync(() => workflow.CheckAsync(id, comment, actorEmployeeId, actorRoles, ipAddress, userAgent));
    }

    /// <summary>The answer of one discipline to the inter-discipline check (Approve, Comment or Reject); the user needs an employee with a discipline.</summary>
    [PEMS.Application.Common.PemsOperation("EngineeringDocument", "IdcRespond")]
    public async Task<(bool Success, string? Error)> IdcRespondAsync(int id, string decision, string? comment, int? actorEmployeeId, int? actorDisciplineId, string? ipAddress, string? userAgent)
    {
        if (!actorDisciplineId.HasValue || !actorEmployeeId.HasValue) return (false, "کارمند مرتبط با این کاربر یا دیسیپلینش مشخص نیست.");
        return await RunAsync(() => workflow.IdcRespondAsync(id, decision, comment, actorEmployeeId.Value, actorDisciplineId.Value, ipAddress, userAgent));
    }

    /// <summary>Only a Checked document is approved, and only by a user of its own discipline (unless the role may approve every discipline); the separation of duties is the guard of the action.</summary>
    [PEMS.Application.Common.PemsOperation("EngineeringDocument", "Approve", "EngineeringDocuments.Approve")]
    public async Task<(bool Success, string? Error)> ApproveAsync(int id, string? comment, int? actorEmployeeId, List<string> actorRoles, string? ipAddress, string? userAgent)
    {
        var document = await DocumentAsync(id);
        if (document == null) return (false, NotFound);
        if (document.Status != "Checked") return (false, "Only checked documents can be approved");
        if (!await CanApproveDisciplineAsync(document.DisciplineId, actorEmployeeId, actorRoles)) return (false, "You can only approve documents in your own discipline");
        return await RunAsync(() => workflow.ApproveAsync(id, comment, actorEmployeeId, actorRoles, ipAddress, userAgent));
    }

    // the approval is limited to the document's own discipline unless the role may approve every discipline (the module permission is the floor of the operation)
    private async Task<bool> CanApproveDisciplineAsync(int? documentDisciplineId, int? employeeId, List<string> roles)
    {
        if ((await access.AuthorizeForRolesAsync(roles, "EngineeringDocuments", "ApproveAllDisciplines")).Allowed) return true;
        if (!documentDisciplineId.HasValue) return true;     // a document without a discipline has no restriction
        if (!employeeId.HasValue) return false;
        var employee = await context.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.EmployeeId == employeeId.Value);
        return employee != null && employee.DisciplineId == documentDisciplineId.Value;
    }

    /// <summary>A Submitted or a Checked document is rejected.</summary>
    [PEMS.Application.Common.PemsOperation("EngineeringDocument", "Reject")]
    public async Task<(bool Success, string? Error)> RejectAsync(int id, string? comment, int? actorEmployeeId, List<string> actorRoles, string? ipAddress, string? userAgent)
    {
        var document = await DocumentAsync(id);
        if (document == null) return (false, NotFound);
        if (document.Status != "Submitted" && document.Status != "Checked") return (false, "Only submitted or checked documents can be rejected");
        return await RunAsync(() => workflow.RejectAsync(id, comment, actorEmployeeId, actorRoles, ipAddress, userAgent));
    }

    /// <summary>Only an Approved document is issued.</summary>
    [PEMS.Application.Common.PemsOperation("EngineeringDocument", "Issue")]
    public async Task<(bool Success, string? Error)> IssueAsync(int id, string? comment, string deliveryUnitType, int? deliveryDepartmentId, string? externalReceiverName, string? letterNumber, string? letterSubject, string? letterBody,
        string? issuePurpose, int? actorEmployeeId, List<string> actorRoles, string? ipAddress, string? userAgent)
    {
        var document = await DocumentAsync(id);
        if (document == null) return (false, NotFound);
        if (document.Status != "Approved") return (false, "Only approved documents can be issued");
        return await RunAsync(() => workflow.IssueAsync(id, comment, actorEmployeeId, actorRoles, deliveryUnitType, deliveryDepartmentId, externalReceiverName, letterNumber, letterSubject, letterBody, issuePurpose, ipAddress, userAgent));
    }

    /// <summary>A Submitted or a Checked document goes back to its author for correction.</summary>
    [PEMS.Application.Common.PemsOperation("EngineeringDocument", "ReviseAndResubmit")]
    public async Task<(bool Success, string? Error)> ReviseAndResubmitAsync(int id, string? comment, int? actorEmployeeId, List<string> actorRoles, string? ipAddress, string? userAgent)
    {
        var document = await DocumentAsync(id);
        if (document == null) return (false, NotFound);
        if (document.Status != "Submitted" && document.Status != "Checked") return (false, "Only submitted or checked documents can be returned for revision");
        return await RunAsync(() => workflow.ReviseAndResubmitAsync(id, comment, actorEmployeeId, actorRoles, ipAddress, userAgent));
    }

    [PEMS.Application.Common.PemsOperation("EngineeringDocument", "RecordClientResponse")]
    public Task<(bool Success, string? Error)> RecordClientResponseAsync(int id, string clientStatus, int incomingLetterId, string? clientComment, int? actorEmployeeId, List<string> actorRoles, string? ipAddress, string? userAgent)
        => RunAsync(() => workflow.RecordClientResponseAsync(id, clientStatus, incomingLetterId, clientComment, actorEmployeeId, actorRoles, ipAddress, userAgent));
}
