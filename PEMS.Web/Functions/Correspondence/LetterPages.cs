using System.Globalization;
using PEMS.Application.Common;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Web.Helpers;
using PEMS.Web.Security;
using PEMS.Web.Services;

namespace PEMS.Web.Functions.Correspondence;

/// <summary>SCRUM-828: the export of the letter list as an operation (see <c>ILetterPagesOperations</c> (removed, SCRUM-1324)).</summary>
public sealed class LetterPagesFunctions(ILetterService letters, IPermissionService permissions, ICurrentUserService currentUser)
{
    private static readonly string[] KnownPriorities = ["Low", "Normal", "High", "Urgent"];
    private static int? Int(string? s) => int.TryParse(s, out var v) ? v : null;
    private static DateTime? Date(string? s) => DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
    private static bool Flag(string? s) => string.Equals(s, "true", StringComparison.OrdinalIgnoreCase);
    private static bool? Tri(string? s) => string.IsNullOrWhiteSpace(s) ? null : Flag(s);
    private static string? Text(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private async Task<bool> ConfidentialAsync() => currentUser.Roles.Contains("SystemAdmin") || await permissions.HasPermissionAsync(currentUser.Roles, "Correspondence", "Approve");

    private static LetterAdvancedFilter Advanced(string? priority, string? hasAttachments, string? hasReferrals, string? overdueReferral, string? overdueResponse, string? unread, string? q, string? folder, string? tagId, string? confidentiality, string? view)
        => new()
        {
            Priority = KnownPriorities.FirstOrDefault(p => string.Equals(p, priority?.Trim(), StringComparison.OrdinalIgnoreCase)), HasAttachments = Tri(hasAttachments), HasReferrals = Tri(hasReferrals), OverdueReferralOnly = Flag(overdueReferral),
            OverdueResponseOnly = Flag(overdueResponse), UnreadOnly = Flag(unread), Query = Text(q), Folder = LetterFolders.Normalize(folder), TagId = Int(tagId), Confidentiality = Text(confidentiality),
            ThreadRootsOnly = string.Equals(view, "thread", StringComparison.OrdinalIgnoreCase), SortDescending = true
        };

    [PEMS.Application.Common.PemsOperation("LetterPage", "Export", "Correspondence.View")]
    public async Task<LetterFileResult> ExportAsync(string? format = null, string? letterType = null, string? letterNumber = null, string? subject = null, string? sender = null, string? receiver = null, string? projectId = null, string? disciplineId = null, string? status = null,
        string? fromDate = null, string? toDate = null, string? starred = null, string? priority = null, string? hasAttachments = null, string? hasReferrals = null, string? overdueReferral = null, string? overdueResponse = null, string? unread = null,
        string? q = null, string? folder = null, string? tagId = null, string? confidentiality = null, string? view = null)
    {
        var items = await letters.ExportAsync(Text(letterType), Text(letterNumber), Text(subject), Text(sender), Text(receiver), Int(projectId), Int(disciplineId), Text(status), Date(fromDate), Date(toDate), await ConfidentialAsync(), currentUser.UserId, Flag(starred),
            Advanced(priority, hasAttachments, hasReferrals, overdueReferral, overdueResponse, unread, q, folder, tagId, confidentiality, view));
        var stamp = DateTime.Now.ToString("yyyyMMdd_HHmm");
        return string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase)
            ? new(true, null, LetterListExport.BuildCsv(items), $"Correspondence_{stamp}.csv", "text/csv; charset=utf-8")
            : new(true, null, LetterListExport.BuildExcel(items), $"Correspondence_{stamp}.xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
    }
}
