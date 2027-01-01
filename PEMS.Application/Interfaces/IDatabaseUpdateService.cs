using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

/// <summary>Code-first database installer/updater.</summary>
public interface IDatabaseUpdateService
{
    [PEMS.Application.Common.PemsOperation("DatabaseUpdate", "Status", Roles = "SystemAdmin")]
    Task<DatabaseUpdateStatusDto> GetStatusAsync(CancellationToken ct = default);

    /// <summary>Applies the install or the pending updates. A schema without migration history is never modified.</summary>
    [PEMS.Application.Common.PemsOperation("DatabaseUpdate", "Apply", Roles = "SystemAdmin")]
    Task<DatabaseUpdateResultDto> ApplyAsync(string trigger, string? performedBy, CancellationToken ct = default);

    /// <summary>Installs what this version ships again although it is installed, which puts back what is missing in the database (a start with the same version
    /// does not look).</summary>
    [PEMS.Application.Common.PemsOperation("DatabaseUpdate", "Reinstall", Roles = "SystemAdmin")]
    Task<PEMS.Application.Common.OperationAnswer> ReinstallAsync(string? performedBy, CancellationToken ct = default);

    /// <summary>Takes up a database without migration history that equals the state this version leaves: writes the history and changes nothing else.</summary>
    [PEMS.Application.Common.PemsOperation("DatabaseUpdate", "Adopt", Roles = "SystemAdmin")]
    Task<PEMS.Application.Common.OperationAnswer> AdoptAsync(string? performedBy, CancellationToken ct = default);

    /// <summary>The definitions of the product this installation changed, which an update left as they are.</summary>
    [PEMS.Application.Common.PemsOperation("DatabaseUpdate", "Kept", Roles = "SystemAdmin")]
    Task<List<KeptDefinition>> KeptAsync(string? culture = null, CancellationToken ct = default);
}
