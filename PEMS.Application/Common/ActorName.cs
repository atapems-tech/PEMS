namespace PEMS.Application.Common;

/// <summary>The name every create and update stamps (CreatedBy, ModifiedBy, UpdatedBy, the audit row's user). A write that names no user (a flow effect, a job,
/// an import, a system action) is stamped with <see cref="System"/> instead of a NULL, so no row has an empty actor.</summary>
public static class ActorName
{
    public const string System = "system";

    /// <summary>The user name, or <see cref="System"/> when there is none.</summary>
    public static string Resolve(string? userName) => string.IsNullOrWhiteSpace(userName) ? System : userName;
}
