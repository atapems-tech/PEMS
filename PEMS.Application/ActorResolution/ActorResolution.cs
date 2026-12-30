namespace PEMS.Application.ActorResolution;

/// <summary>What the search for an actor found, or why it found nobody.</summary>
public static class ActorResolutionStates
{
    public const string Resolved = "RESOLVED";
    public const string MultipleEligibleActors = "MULTIPLE_ELIGIBLE_ACTORS";
    public const string NoConfiguration = "NO_CONFIGURATION";
    public const string NoEligibleActor = "NO_ELIGIBLE_ACTOR";
    public const string RequesterOnly = "REQUESTER_ONLY";
    public const string InactiveActor = "INACTIVE_ACTOR";
    public const string WrongOrganizationScope = "WRONG_ORGANIZATION_SCOPE";
    public const string MissingPermission = "MISSING_PERMISSION";

    public const string OrganizationResolutionRequired = "ORGANIZATION_RESOLUTION_REQUIRED";

    public const string NotApplicable = "NOT_APPLICABLE";

    public static bool IsUsable(string state) => state is Resolved or MultipleEligibleActors;
}

public sealed record ActorResolutionRequest(
    string ResponsibilityKey,
    int RequesterEmployeeId,
    IReadOnlyDictionary<string, string?> Context,
    DateTime? AsOf = null);

public sealed record ActorCandidate(int EmployeeId, string EmployeeName, string Reason);

public sealed record ActorExclusion(int EmployeeId, string EmployeeName, string Code, string Detail);

public sealed class ActorResolutionResult
{
    public string ResponsibilityKey { get; init; } = string.Empty;
    public string State { get; set; } = ActorResolutionStates.NoConfiguration;
    public string Strategy { get; set; } = "Queue";
    public List<ActorCandidate> Candidates { get; } = new();
    public List<int> SelectedEmployeeIds { get; } = new();
    public List<ActorExclusion> Excluded { get; } = new();

    /// <summary>For NOT_APPLICABLE: why the step is skipped (such as RequesterIsCEO).</summary>
    public string? SkipReason { get; set; }

    public string? Detail { get; set; }

    // --- how the manager was found (organization structure) ---
    /// <summary>For ORGANIZATION_RESOLUTION_REQUIRED: the code of the problem (PEMS.Application.Organization.OrganizationIssueCodes).</summary>
    public string? OrganizationIssue { get; set; }
    public int? RequesterPositionId { get; set; }
    public int? ResolvedPositionId { get; set; }

    /// <summary>The path to the answer, such as "Employee → Primary Position → Parent Position → Holder".</summary>
    public List<string> ResolutionPath { get; } = new();

    public bool IsUsable => ActorResolutionStates.IsUsable(State);

    /// <summary>The snapshot an open task keeps of this answer: who was found, who was left out and why, over which path. An open task is never resolved
    /// again.</summary>
    public string ToJson() => System.Text.Json.JsonSerializer.Serialize(new
    {
        ResponsibilityKey, State, Strategy, SkipReason, Detail, OrganizationIssue, RequesterPositionId, ResolvedPositionId, ResolutionPath,
            ResolvedAt = Clock.Now,
        Candidates = Candidates.Select(c => new { c.EmployeeId, c.EmployeeName, c.Reason }),
        Selected = SelectedEmployeeIds,
        Excluded = Excluded.Select(e => new { e.EmployeeId, e.EmployeeName, e.Code, e.Detail }),
    });
}

public sealed record ActorDataQualityFinding(string Severity, string Code, string ResponsibilityKey, string Message);

/// <summary>Answers who may act on this step for this record.</summary>
public interface IEnterpriseActorResolver
{
    Task<ActorResolutionResult> ResolveAsync(ActorResolutionRequest request, CancellationToken ct = default);

    Task<IReadOnlyList<ActorDataQualityFinding>> GetDataQualityAsync(CancellationToken ct = default);
}
