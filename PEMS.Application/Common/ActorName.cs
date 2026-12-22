namespace PEMS.Application.Common;

/// <summary>
/// SCRUM-1250: the name every create and update stamps (CreatedBy, ModifiedBy, UpdatedBy, the audit row's user). A write that names no user (a flow effect, a job, an import, a system action) is
/// stamped with <see cref="System"/> instead of a NULL, so no row has an empty actor. The EF stamping (PEMSDbContext) and the record engine (RecordWrites, RecordAudit and the stamps of the other
/// record writes) all go through <see cref="Resolve"/>.
/// </summary>
public static class ActorName
{
    /// <summary>The name of the system actor.</summary>
    public const string System = "system";

    /// <summary>The user name, or <see cref="System"/> when there is none.</summary>
    public static string Resolve(string? userName) => string.IsNullOrWhiteSpace(userName) ? System : userName;
}
