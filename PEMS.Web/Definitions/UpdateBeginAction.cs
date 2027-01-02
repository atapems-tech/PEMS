using System.Globalization;
using PEMS.Application.Checks;
using PEMS.Persistence.Identity;
using PEMS.Shared.Updates;
using PEMS.UI.Abstractions;
using PEMS.Web.Updates;

namespace PEMS.Web.Definitions;

/// <summary><c>update.begin</c>: plans the update that was tried, for the time <c>at</c> of this server or in a minute, when PEMS may be closed for
/// <c>minutes</c>, and tells every user. Nothing begins while one of the checks says no. Its definition asks for the security key first.</summary>
public sealed class UpdateBeginAction(ProgramUpdates updates, UpdateChecks checks, IServiceScopeFactory scopes) : DefinitionHandler("update.begin"), IActionHandler
{
    public override IReadOnlyCollection<string>? AllowedRoles => [SystemRoles.SystemAdmin];

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var at = TimeOf(invocation.Values.GetValueOrDefault("at"));
        if (at < DateTime.UtcNow) return ActionOutcome.Refused("at", DefaultTexts.Text("update.past"));
        if (!int.TryParse(invocation.Values.GetValueOrDefault("minutes"), NumberStyles.None, CultureInfo.InvariantCulture, out var minutes))
            return ActionOutcome.Refused("minutes", DefaultTexts.Text("update.minutes"));
        if (updates.Now is not { Stage: UpdateStage.Tried, Back: null } state) return ActionOutcome.Refused(DefaultTexts.Text("update.notTried"));
        var begins = at ?? DateTime.UtcNow + UpdateNotice.Shortest;
        if (ServerCheck.Refusal(await checks.NowAsync(state, begins, minutes, invocation.UserName, ct)) is { } refusal)
            return ActionOutcome.Refused(TranslatableText.Literal(refusal));
        if (!updates.Plan(begins, invocation.UserName, minutes)) return ActionOutcome.Refused(DefaultTexts.Text("update.notTried"));
        await UpdateNotice.TellAsync(scopes, begins, minutes, ct);
        return ActionOutcome.Done();
    }

    private static DateTime? TimeOf(string? typed)
        => DateTime.TryParse(typed, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal | DateTimeStyles.AdjustToUniversal, out var at) ? at : null;
}

/// <summary><c>update.back</c>: plans the way back to the version before, in a minute, and tells every user. When it would leave out what was entered since the
/// update, it asks for <c>understood</c>. Its definition asks for the security key first.</summary>
public sealed class UpdateBackAction(ProgramUpdates updates, WayBackOffer offer, IServiceScopeFactory scopes) : DefinitionHandler("update.back"), IActionHandler
{
    private const int Minutes = 15;   // told to the users; the work itself is a backup and a start

    public override IReadOnlyCollection<string>? AllowedRoles => [SystemRoles.SystemAdmin];

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        if (offer.Now() is not var (before, _)) return ActionOutcome.Refused(DefaultTexts.Text("update.back.none"));
        if (!before.IsLossless && invocation.Values.GetValueOrDefault("understood") != "true") return ActionOutcome.Refused("understood", DefaultTexts.Text("update.back.loss"));
        var begins = DateTime.UtcNow + UpdateNotice.Shortest;
        if (!updates.GoesBack(before, begins, invocation.UserName)) return ActionOutcome.Refused(DefaultTexts.Text("update.back.none"));
        await UpdateNotice.TellAsync(scopes, begins, Minutes, ct);
        return ActionOutcome.Done();
    }
}
