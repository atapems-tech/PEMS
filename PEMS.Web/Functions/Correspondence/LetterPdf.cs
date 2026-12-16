using System.Collections;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Web.Definitions;
using PEMS.Web.Security;
using PEMS.Web.Services;

namespace PEMS.Web.Functions.Correspondence;

/// <summary>
/// SCRUM-1324 (W2-D, G-DL): the record of the letter PDF (was the operation LetterPdf.Record of LetterPdfOperations, SCRUM-839) as the named query <c>correspondence.letter-pdf</c>: the
/// dataset <c>letter</c> of the PDF layout <c>letter-pdf</c> (<c>GET /x/letter-pdf?id=</c>) reads it with the same floor, Correspondence.View, and the same access rule as the letter page
/// (LetterService.GetDetailForViewerAsync: a letter the reader may not see refuses the file, an unknown one gives an empty record). The code is unchanged.
/// </summary>
public sealed class LetterPdfQuery : NamedListQuery
{
    public override string Name => "correspondence.letter-pdf";
    protected override string? Right => "Correspondence.View";

    protected override async Task<IEnumerable?> ReadAsync(NamedQueryCall call, CancellationToken ct)
    {
        var id = Arg<int>(call, "id");
        var services = call.Services;
        var letters = services.GetRequiredService<ILetterService>();
        var sanitizer = services.GetRequiredService<IRichTextSanitizerService>();
        var permissions = services.GetRequiredService<IPermissionService>();
        var currentUser = services.GetRequiredService<ICurrentUserService>();
        var context = services.GetRequiredService<PEMSDbContext>();
        var configuration = services.GetRequiredService<IConfiguration>();

        var userId = currentUser.UserId;
        int? employeeId = userId.HasValue ? await context.Users.Where(u => u.Id == userId.Value).Select(u => u.EmployeeId).FirstOrDefaultAsync(ct) : null;
        var canSeeAll = currentUser.Roles.Contains("SystemAdmin") || await permissions.HasPermissionAsync(currentUser.Roles, "Correspondence", "Approve");
        var access = await letters.GetDetailForViewerAsync(id, new LetterViewer(userId, employeeId, canSeeAll, currentUser.UserName));
        if (access.Outcome == LetterAccessOutcome.Forbidden) throw new UnauthorizedAccessException();
        if (access.Outcome != LetterAccessOutcome.Ok) return new List<LetterPdfRow>();
        var detail = access.Detail!;
        var l = detail.Letter;
        var head = LetterheadSettings.From(configuration);
        string Names(string type) => string.Join("\u060C ", detail.Recipients.Where(r => r.RecipientType == type).Select(r => r.DisplayName));
        var to = Names("To");
        if (string.IsNullOrWhiteSpace(to)) to = l.Receiver ?? "";
        var from = !string.IsNullOrWhiteSpace(l.SenderName)
            ? l.SenderName + (string.IsNullOrWhiteSpace(l.SenderTitle) ? "" : " - " + l.SenderTitle) + (string.IsNullOrWhiteSpace(l.SenderDepartmentName) ? "" : " (" + l.SenderDepartmentName + ")")
            : l.Sender ?? "";
        var contact = string.Join("  ", new[] { head.Phone, head.Website }.Where(v => !string.IsNullOrWhiteSpace(v)));
        return new List<LetterPdfRow> { new(head.CompanyName, head.Address, contact.Length == 0 ? null : contact, l.LetterNumber, l.LetterDate, l.ReferenceNumber, l.Category, from.Length == 0 ? null : from, to.Length == 0 ? null : to, Names("Cc") is { Length: > 0 } cc ? cc : null,
            l.Subject, sanitizer.ToPlainText(detail.Body), l.SenderName, l.SenderTitle, l.SenderDepartmentName, string.IsNullOrWhiteSpace(l.SignedByName) ? null : $"{l.SignedByName} {l.SignedDate:yyyy-MM-dd}", l.ConfidentialityLevel, l.Priority, DateTime.Now) };
    }
}
