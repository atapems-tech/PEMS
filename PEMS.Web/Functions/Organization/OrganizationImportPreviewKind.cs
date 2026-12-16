using PEMS.Application.Imports;
using PEMS.Application.Interfaces;
using PEMS.Application.Organization;
using PEMS.Web.Security;

namespace PEMS.Web.Functions.Organization;

// SCRUM-1340 (W5-D): moved from PEMS.Web/Services/ImportPreviewKinds.cs into the home of the module organization, unchanged; the home registers it as IImportPreviewKind.
/// <summary>SCRUM-948: the organization structure workbook as a preview kind (SystemAdmin only, as OrganizationImportController). The file is all or nothing:
/// any error rejects it, so a commit is allowed only without errors. Each error and warning is one row; the counts of the baseline result page are the detail line.</summary>
public sealed class OrganizationImportPreviewKind(IOrganizationImportService import, ICurrentUserService currentUser) : IImportPreviewKind
{
    public string Kind => "organization";

    public Task<bool> CanUseAsync() => Task.FromResult(currentUser.Roles.Contains(PEMS.Persistence.Identity.SystemRoles.SystemAdmin, StringComparer.OrdinalIgnoreCase));

    public async Task<ImportPreviewOutcome> RunAsync(byte[] file, bool commit)
    {
        OrganizationImportResult r;
        using (var s = new MemoryStream(file)) r = await import.ImportAsync(s, commit);
        var rows = new List<ImportPreviewRow>();
        var n = 0;
        foreach (var e in r.Errors) rows.Add(new ImportPreviewRow(++n, "Error", false, "Rejected", e));
        foreach (var w in r.Warnings) rows.Add(new ImportPreviewRow(++n, "Warning", true, "Warning", w));
        var changed = r.PositionsCreated + r.PositionsUpdated + r.AssignmentsCreated + r.AssignmentsUpdated;
        var read = changed + r.Unchanged;
        var detail = $"Positions created {r.PositionsCreated}, updated {r.PositionsUpdated} · Assignments created {r.AssignmentsCreated}, updated {r.AssignmentsUpdated} · Unchanged {r.Unchanged}";
        return new ImportPreviewOutcome(read, r.Errors.Count == 0 ? read : 0, r.Errors.Count, r.Committed, r.Errors.Count == 0, detail, rows, r);
    }
}
