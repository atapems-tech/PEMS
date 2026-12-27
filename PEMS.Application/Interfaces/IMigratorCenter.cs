namespace PEMS.Application.Interfaces;

/// <summary>What the migrator center answers: <c>Succeeded</c> and a <c>Message</c> in plain words (shown by the action that ran the operation).</summary>
public sealed record MigratorResult(bool Succeeded, string Message, string? MessageFa = null);

/// <summary>The migrator center as operations of stored pages: upload a signed package and see what the migrator would do with it (inspect, read only), then
/// run it with a confirmation (an install on an empty database, an update with the migrations, a feed through the entity write actions, or a definitions
/// package). The definitions of any package are imported as drafts into the runner's open change set (through IDefinitionPackages), so they are checked and
/// published there; nothing here publishes a definition.</summary>
public interface IMigratorCenter
{
    [PEMS.Application.Common.PemsOperation("Migrator", "Inspect", Roles = "SystemAdmin")]
    Task<MigratorResult> InspectAsync(byte[] package, string actor);

    /// <summary>Runs the package after the explicit <paramref name="confirm"/>: verifies it, decides install, update, feed or refeed, takes the backup the
    /// update service takes first, applies, and records the run (table AppliedPackages).</summary>
    [PEMS.Application.Common.PemsOperation("Migrator", "Run", Roles = "SystemAdmin")]
    Task<MigratorResult> RunAsync(byte[] package, bool confirm, string actor);
}
