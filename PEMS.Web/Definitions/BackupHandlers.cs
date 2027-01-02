using System.Globalization;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Recovery;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.UI.Abstractions;
using PEMS.Web.Configuration;

namespace PEMS.Web.Definitions;

// The page of the backups: what is there, the plan, make one now, restore one. All only for the system administrator.

/// <summary><c>backups</c>: the backups of this installation, the newest first: <c>id, at, kind, by, version, size</c> (MB)<c>, state, fault, place,
/// locked, canRestore</c>.</summary>
public sealed class BackupsProvider(BackupStore backups) : DefinitionHandler("backups"), IGridDataProvider
{
    private const long Mb = 1 << 20;

    public override IReadOnlyCollection<string>? AllowedRoles => [SystemRoles.SystemAdmin];

    public Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
        => Task.FromResult(GridRows.Answer(backups.List().Select((backup, place) => Row(backup, place == 0 && backups.IsBusy)), request.Grid));

    private Dictionary<string, object?> Row(BackupInfo backup, bool newestAtWork) => new()
    {
        ["id"] = backup.Id, ["at"] = DateTime.SpecifyKind(Clock.Local(backup.CreatedAtUtc), DateTimeKind.Unspecified), ["kind"] = backup.Kind.ToString(),
        ["by"] = backup.By, ["version"] = backup.Version, ["size"] = backup.DatabaseBytes is { } bytes ? (bytes + backup.FilesBytes) / Mb + 1 : null,
        ["state"] = backup is { State: BackupState.Broken, Fault: null } ? newestAtWork ? "AtWork" : "Cut" : backup.State.ToString(),
        ["fault"] = backup.Fault, ["place"] = backups.DatabaseFileOf(backup), ["canRestore"] = backup.State != BackupState.Broken,
        ["locked"] = backup.Lock is not null && backups.KeyOf(backup, null) is null,
    };
}

/// <summary><c>backup-plan</c>: one row: the plan (<c>dailyAt, keepCount, keepDays</c>), the folder, whether the backups are encrypted (<c>encrypted</c>, in words
/// <c>protection</c>), whether a backup is being made, and how the last restore ended.</summary>
public sealed class BackupPlanProvider(BackupStore backups, IConfiguration settings) : DefinitionHandler("backup-plan"), IGridDataProvider
{
    public override IReadOnlyCollection<string>? AllowedRoles => [SystemRoles.SystemAdmin];

    public Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        var (plan, isEncrypted) = (BackupPlan.Of(settings), BackupPasswordSettings.Of(settings) is not null);
        var row = new Dictionary<string, object?>
        {
            ["dailyAt"] = plan.DailyAt?.ToString(BackupPlan.TimeForm, CultureInfo.InvariantCulture), ["keepCount"] = plan.KeepCount, ["keepDays"] = plan.KeepDays,
            ["folder"] = backups.Folder ?? Said("backup.noFolder"), ["encrypted"] = isEncrypted,
            ["protection"] = Said(isEncrypted ? "backup.password.on" : "backup.password.off"), ["now"] = Said(backups.IsBusy ? "backup.atWork" : "backup.idle"),
            ["plan"] = plan.DailyAt is { } at ? Said("backup.daily", at.ToString(BackupPlan.TimeForm, CultureInfo.InvariantCulture), plan.KeepCount, plan.KeepDays)
                : Said("backup.notDaily", plan.KeepCount, plan.KeepDays),
            ["lastRestore"] = backups.LastRestore is { } last
                ? Said("backup.restore." + last.State, Clock.Local(last.AtUtc).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), last.Backup, last.Reason) : null,
        };
        return Task.FromResult<(IReadOnlyList<object>, int)>(([row], 1));

        string Said(string key, params object?[] values) => DefaultTexts.In(DefaultTexts.Format(key, values), request.Culture);
    }
}

/// <summary><c>backup.make</c>: a backup in the background; it stands in the list as soon as it is begun.</summary>
public sealed class BackupMakeAction(BackupStore backups, IServiceScopeFactory scopes) : DefinitionHandler("backup.make"), IActionHandler
{
    public override IReadOnlyCollection<string>? AllowedRoles => [SystemRoles.SystemAdmin];

    public Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        if (!backups.IsWhole) return Task.FromResult(ActionOutcome.Refused(DefaultTexts.Text("backup.noFolder")));
        if (backups.IsBusy) return Task.FromResult(ActionOutcome.Refused(DefaultTexts.Text("backup.atWork")));
        using var scope = ActionScope.Open(scopes);
        var by = invocation.UserName;
        scope.ServiceProvider.GetRequiredService<IBackgroundJobClient>().Enqueue<BackupJob>(job => job.RunAsync(BackupKind.Asked, by));
        return Task.FromResult(ActionOutcome.Done());
    }
}

/// <summary><c>backup.plan</c>: keeps <c>dailyAt</c> (HH:mm, or empty for none), <c>keepCount</c> and <c>keepDays</c>; they count at once.</summary>
public sealed class BackupPlanAction(BackupStore backups, IServiceScopeFactory scopes) : DefinitionHandler("backup.plan"), IActionHandler
{
    private const int MostCount = 1000, MostDays = 3650;

    public override IReadOnlyCollection<string>? AllowedRoles => [SystemRoles.SystemAdmin];

    public Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct) => Task.FromResult(Execute(invocation));

    private ActionOutcome Execute(ActionInvocation invocation)
    {
        if (!backups.IsWhole) return ActionOutcome.Refused(DefaultTexts.Text("backup.noFolder"));
        var given = invocation.Values.GetValueOrDefault("dailyAt");
        var at = BackupPlan.TimeOf(given);
        var (count, days) = (Number(invocation, "keepCount"), Number(invocation, "keepDays"));
        var refused = ActionOutcome.RefusedAll(new[]
        {
            ("dailyAt", string.IsNullOrWhiteSpace(given) || at is not null, DefaultTexts.Text("backup.refused.time")),
            ("keepCount", count is >= 1 and <= MostCount, DefaultTexts.Format("backup.refused.number", MostCount)),
            ("keepDays", days is >= 1 and <= MostDays, DefaultTexts.Format("backup.refused.number", MostDays)),
        }.Where(c => !c.Item2).Select(c => ((string?)c.Item1, c.Item3)));
        if (refused is not null) return refused;

        using var scope = ActionScope.Open(scopes);
        scope.ServiceProvider.GetRequiredService<OwnSettings>().KeepNow(new BackupPlan(at, count!.Value, days!.Value).Settings());
        scope.ServiceProvider.ScheduleBackups();
        return ActionOutcome.Done();
    }

    private static int? Number(ActionInvocation invocation, string name)
        => int.TryParse(invocation.Values.GetValueOrDefault(name), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;
}

/// <summary><c>backup.password</c>: from now on backups are encrypted with <c>password</c> (and again <c>repeat</c>), or not any more when <c>encrypted</c> is
/// off. Backups that are there keep theirs.</summary>
public sealed class BackupPasswordAction(BackupStore backups, IServiceScopeFactory scopes) : DefinitionHandler("backup.password"), IActionHandler
{
    public override IReadOnlyCollection<string>? AllowedRoles => [SystemRoles.SystemAdmin];

    public Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct) => Task.FromResult(Execute(invocation));

    private ActionOutcome Execute(ActionInvocation invocation)
    {
        if (!backups.IsWhole) return ActionOutcome.Refused(DefaultTexts.Text("backup.noFolder"));
        var isOn = invocation.Values.GetValueOrDefault("encrypted") == "true";
        var password = invocation.Values.GetValueOrDefault("password") ?? "";
        if (isOn && password.Length < BackupPassword.Shortest)
            return ActionOutcome.Refused("password", DefaultTexts.Format("backup.password.short", BackupPassword.Shortest));
        if (isOn && password != invocation.Values.GetValueOrDefault("repeat")) return ActionOutcome.Refused("repeat", DefaultTexts.Text("backup.password.differs"));

        using var scope = ActionScope.Open(scopes);
        scope.ServiceProvider.GetRequiredService<OwnSettings>().KeepNow(BackupPasswordSettings.Settings(isOn ? BackupPassword.Of(password) : null));
        return ActionOutcome.Done();
    }
}

/// <summary><c>backup.restore</c>: closes the program and puts the backup <c>id</c> back (<see cref="StartWork"/> does it), an encrypted one with its
/// <c>password</c>. Its definition asks for the security key first.</summary>
public sealed class BackupRestoreAction(BackupStore backups, IServiceScopeFactory scopes) : DefinitionHandler("backup.restore"), IActionHandler
{
    public override IReadOnlyCollection<string>? AllowedRoles => [SystemRoles.SystemAdmin];

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        if (backups.Find(invocation.Values.GetValueOrDefault("id")) is not { } backup) return ActionOutcome.Refused(DefaultTexts.Text("backup.refused.files"));
        if (backups.IsBusy) return ActionOutcome.Refused(DefaultTexts.Text("backup.atWork"));
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var known = services.GetRequiredService<PEMSDbContext>().Database.GetMigrations().ToHashSet(StringComparer.Ordinal);
        if (await backups.RefusalAsync(backup, known, ct) is { } refusal) return ActionOutcome.Refused(refusal);
        var key = backups.KeyOf(backup, invocation.Values.GetValueOrDefault("password"));
        if (backup.Lock is not null && key is null) return ActionOutcome.Refused("password", DefaultTexts.Text("backup.password.wrong"));
        return services.GetRequiredService<ProgramStart>().AskRestore(backup.Id, invocation.UserName, key) ? ActionOutcome.Done()
            : ActionOutcome.Refused(DefaultTexts.Text("start.restoring"));
    }
}
