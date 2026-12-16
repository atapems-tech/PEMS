using System.Text.Json.Nodes;

namespace PEMS.Application.Imports;

/// <summary>
/// SCRUM-1305 (E2-A, IA3): a <b>named import step</b>, the hook of the generic staged import (<c>record.import.stage</c> and <c>record.import.commit</c>) for logic a profile cannot say as data.
/// Steps are registered in one list (<c>AddScoped&lt;IImportStep, ...&gt;</c>) and a profile names one per hook: <c>"hooks": { "parse": "mdr.read-revisions", "validate": "rcm.check-strategy",
/// "commit": "mrs.post-inventory" }</c>. The name rule is the one of <see cref="PEMS.Application.Interfaces.INamedFunction"/>: lowercase slugs joined by dots, the module first.
/// <list type="bullet">
/// <item><c>parse</c> runs at stage, after the file is read and before the rows are classified; it may replace the rows (<see cref="ImportStepResult.Rows"/>), for example to turn repeated column blocks into child rows.</item>
/// <item><c>validate</c> runs at stage, after the rows are classified; its errors make their rows error rows.</item>
/// <item><c>commit</c> runs inside the commit's transaction, after the rows are written, on the same services (so the same connection); an error undoes the whole commit and lands on its rows.</item>
/// </list>
/// </summary>
public interface IImportStep
{
    /// <summary>The name a profile calls: lowercase slugs joined by dots, the module first (<c>mrs.post-inventory</c>).</summary>
    string Name { get; }

    Task<ImportStepResult> RunAsync(ImportStepCall call, CancellationToken ct);
}

/// <summary>One row given to a step: the staged row id (0 before the row is staged), its source sheet and row number, its values by field name and the target row it wrote or matches.</summary>
public sealed record ImportStepRow(int StagedRowId, string? Sheet, int SourceRowNumber, IReadOnlyDictionary<string, object?> Values, int? TargetRecordId = null);

/// <summary>
/// What a step is given: the hook (<c>parse</c>, <c>validate</c> or <c>commit</c>), the target record type or model, the batch (0 at parse), the rows, the profile (the stage action's parameters),
/// <paramref name="Flush"/> (the profile's <c>commit.flush</c>: a step that writes through EF saves every n rows, inside the same transaction; 0 = once), the user and the scope's services.
/// </summary>
public sealed record ImportStepCall(string Hook, string Target, int BatchId, IReadOnlyList<ImportStepRow> Rows, JsonObject Profile, int Flush, string? UserName, IReadOnlyCollection<string> Roles,
    string Culture, IServiceProvider Services);

/// <summary>An error of a step on one row (by its staged row id, or at parse by its source row number), on a field or on the row; the text in both languages.</summary>
public sealed record ImportStepError(int StagedRowId, int SourceRowNumber, string? Field, string En, string Fa);

/// <summary>The answer of a step: its row errors, the rows that replace the input (parse only; null = unchanged), or a refusal of the whole file in both languages.</summary>
public sealed record ImportStepResult(IReadOnlyList<ImportStepError> Errors, IReadOnlyList<ImportStepRow>? Rows = null, string? RefusedEn = null, string? RefusedFa = null)
{
    public static readonly ImportStepResult Done = new([]);

    public bool Refused => RefusedEn is not null || RefusedFa is not null;

    public static ImportStepResult Refuse(string en, string fa) => new([], null, en, fa);
}
