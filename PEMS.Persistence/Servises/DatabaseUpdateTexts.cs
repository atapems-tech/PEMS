using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Services;

/// <summary>What the administrator reads about the state and the update of the database.</summary>
internal static class DatabaseUpdateTexts
{
    public static string NotStarted(string reason) =>
        Say("database.backupFailed", reason);

    public static string OutcomeOf(DatabaseUpdateRun run, bool install) => (run.Succeeded, install) switch
    {
        (true, true) => Say("database.installed", run.MigrationsApplied),
        (true, false) =>
            Say("database.updated", run.MigrationsApplied),
        (_, true) => Say("database.installFailed", run.Error),
        _ => Say("database.updateFailed", run.Error)
    } + (run.BackupFile is null ? "" : " " + Say("database.preUpdateBackup", run.BackupFile));

    private static string First(IEnumerable<string> migrations) => string.Join(", ", migrations.Take(3));

    public static string Describe(DatabaseUpdateStatusDto s) => s.State switch
    {
        DatabaseSetupState.FirstRun =>
            Say("database.empty", s.PendingMigrations.Count),
        DatabaseSetupState.UpdateAvailable =>
            Say("database.updatesPending", s.PendingMigrations.Count),
        DatabaseSetupState.UpToDate =>
            Say("database.upToDate"),
        DatabaseSetupState.UnmanagedSchema =>
            Say("database.noHistory"),
        DatabaseSetupState.DatabaseNewerThanApplication when s.IsMixed =>
            Say("database.mixed", s.UnknownMigrations.Count, First(s.UnknownMigrations), s.PendingMigrations.Count, First(s.PendingMigrations)),
        DatabaseSetupState.DatabaseNewerThanApplication =>
            Say("database.newerThanProgram"),
        _ => Say("database.stateUnknown")
    };
}
