using PEMS.Application.Interfaces;

namespace PEMS.Web.Functions.Ai;

/// <summary>The decision of a reviewer to send a file of the intake queue to its module, with the reviewer's corrections.</summary>
public sealed class IntakeFunctions(IIntakeService intake)
{
    [PEMS.Application.Common.PemsOperation("Intake", "Route")]
    public async Task<(bool Success, string? Error)> RouteAsync(int attachmentId, string targetModule, string? category, string? documentType, string? disciplineCode, int? projectId, string? area, string? revisionNo,
        string? issuePurpose, string? vendorName, string? mrNumber, int? userId)
    {
        try
        {
            await intake.RouteAsync(attachmentId, targetModule, category, documentType, disciplineCode, projectId, area, revisionNo, issuePurpose, vendorName, mrNumber, userId);
            return (true, null);
        }
        catch (Exception ex) { return (false, ex.Message); }
    }
}
