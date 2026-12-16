using Microsoft.Extensions.Caching.Memory;
using PEMS.Application.Imports;
using PEMS.Web.Security;

namespace PEMS.Web.Functions.Imports;

/// <summary>
/// SCRUM-1340 (W5-D): in the named-function home of the module imports: the operations of the area ImportPreview, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-948: the generic import preview. The file and its validated result wait in the server cache under a random token bound to the signed-in user for 30 minutes; the browser keeps only the token. Every step asks the kind for its own permission first.
/// Contract: SCRUM-948 (rebaselining SCRUM-892 TB-07): the generic two-step import of the baseline. Validate keeps the file and its validated result under a random token, bound to the user, for 30 minutes (nothing is written); the page <c>/p/import-preview?token=</c> shows the counts and the rows; Commit writes from the kept file and keeps the committed result under a new token. Each kind checks its own permission (the old controllers' checks), so the operations need only a signed-in user.
/// </summary>
public sealed class ImportPreviewFunctions(IEnumerable<IImportPreviewKind> kinds, IMemoryCache cache, ICurrentUserService currentUser)
{
    public const int MaxBytes = 5 * 1024 * 1024;
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);

    private sealed record Kept(string Kind, string? Owner, byte[] File, ImportPreviewOutcome Outcome);

    private string? Owner => currentUser.UserId?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? currentUser.UserName;
    private static string Key(string token) => "import-preview:" + token;

    private IImportPreviewKind? KindOf(string? kind) => kinds.FirstOrDefault(k => string.Equals(k.Kind, kind?.Trim(), StringComparison.OrdinalIgnoreCase));

    private string Keep(string kind, byte[] file, ImportPreviewOutcome outcome)
    {
        var token = Guid.NewGuid().ToString("N");
        cache.Set(Key(token), new Kept(kind, Owner, file, outcome), Lifetime);
        return token;
    }

    /// <summary>The kept preview of this user, or null (unknown, expired or another user's token).</summary>
    private Kept? Find(string? token)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 64) return null;
        return cache.TryGetValue(Key(token.Trim()), out Kept? kept) && kept is not null && kept.Owner == Owner ? kept : null;
    }

    [PEMS.Application.Common.PemsOperation("ImportPreview", "Validate")]
    public async Task<ImportPreviewStepResult> ValidateAsync(string kind, byte[] file)
    {
        var k = KindOf(kind);
        if (k is null || !await k.CanUseAsync()) return new(false, "The operation was refused.");
        if (file is null || file.Length == 0 || file.Length > MaxBytes) return new(false, "Rcm_Err_ImportFileInvalid");
        var outcome = await k.RunAsync(file, commit: false);
        return new(true, null, Keep(k.Kind, file, outcome));
    }

    [PEMS.Application.Common.PemsOperation("ImportPreview", "Summary")]
    public Task<List<ImportPreviewSummaryRow>> SummaryAsync(string token)
    {
        var kept = Find(token);
        if (kept is null) return Task.FromResult(new List<ImportPreviewSummaryRow>());
        var o = kept.Outcome;
        var stage = o.Committed ? "Saved" : "Preview (nothing saved yet)";
        return Task.FromResult(new List<ImportPreviewSummaryRow> { new(token.Trim(), kept.Kind, stage, o.RowsRead, o.RowsAccepted, o.RowsRejected, o.Committed, o.CanCommit && !o.Committed, o.RowsRejected > 0, o.Detail) });
    }

    [PEMS.Application.Common.PemsOperation("ImportPreview", "Rows")]
    public Task<List<ImportPreviewRow>> RowsAsync(string token)
        => Task.FromResult(Find(token)?.Outcome.Rows.ToList() ?? new List<ImportPreviewRow>());

    [PEMS.Application.Common.PemsOperation("ImportPreview", "Commit")]
    public async Task<ImportPreviewStepResult> CommitAsync(string token)
    {
        var kept = Find(token);
        if (kept is null) return new(false, "Rcm_Err_ImportTokenExpired");
        var k = KindOf(kept.Kind);
        if (k is null || !await k.CanUseAsync()) return new(false, "The operation was refused.");
        if (kept.Outcome.Committed) return new(false, "The file was already saved.");
        if (!kept.Outcome.CanCommit) return new(false, "Nothing in this file can be saved; fix the rejected rows and upload it again.");
        var outcome = await k.RunAsync(kept.File, commit: true);
        cache.Remove(Key(token.Trim()));
        return new(true, null, Keep(k.Kind, kept.File, outcome));
    }

    [PEMS.Application.Common.PemsOperation("ImportPreview", "Errors")]
    public async Task<ImportPreviewFileResult> ErrorsAsync(string token)
    {
        var kept = Find(token);
        if (kept is null) return new(false, "Rcm_Err_ImportTokenExpired");
        var k = KindOf(kept.Kind);
        if (k is null || !await k.CanUseAsync()) return new(false, "The operation was refused.");
        var bytes = k.ErrorReport(kept.Outcome);
        return bytes is null ? new(false, "This import has no error report.")
            : new(true, null, bytes, $"{kept.Kind}-import-errors.xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
    }
}
