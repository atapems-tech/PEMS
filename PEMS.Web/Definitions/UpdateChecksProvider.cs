using PEMS.Application.Checks;
using PEMS.Persistence.Identity;
using PEMS.Shared.Updates;
using PEMS.UI.Abstractions;
using PEMS.Web.Updates;

namespace PEMS.Web.Definitions;

/// <summary><c>update-checks</c>: the one list of what has to be right before an update, each line with yes or no: <c>id, name, state, found, toDo</c>. What was
/// found in the file and by the trial is kept; while the update waits to begin, what may change until then is looked at again.</summary>
public sealed class UpdateChecksProvider(ProgramUpdates updates, UpdateChecks checks) : DefinitionHandler("update-checks"), IGridDataProvider
{
    public override IReadOnlyCollection<string>? AllowedRoles => [SystemRoles.SystemAdmin];

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        IReadOnlyList<ServerCheck> now = updates.Now is { Stage: UpdateStage.Tried, Back: null } state ? await checks.NowAsync(state, null, state.ClosedMinutes, state.By, ct) : [];
        string Said(TranslatableText text) => DefaultTexts.In(text, request.Culture);
        return GridRows.Answer(updates.Checks.Concat(now).Select((c, place) => new Dictionary<string, object?>
        {
            ["id"] = place + 1, ["name"] = Said(c.Name ?? DefaultTexts.Text(ServerCheck.Prefix + "group." + c.Group)),
            ["state"] = Said(DefaultTexts.Text("update.check." + c.State)), ["found"] = Said(c.Found), ["toDo"] = c.ToDo is null ? "" : Said(c.ToDo),
        }), request.Grid);
    }
}
