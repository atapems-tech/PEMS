using System.Collections;
using System.Globalization;

namespace PEMS.Web.Definitions;

/// <summary>
/// <c>"opened": "record-seen"</c> on a grid data source: the action that runs after the page host has read one row of it (who has seen the record, the reader's
/// own read flag). The action gets the row's id as <c>id</c> and runs in the reader's name with its own permission and gates. More or fewer rows than one run
/// nothing, and a refusal or an error never changes what was read.
/// </summary>
public static class OpenedAction
{
    public const string Property = "opened";

    /// <summary>The id of the one row of an answer, or null (no row, several rows, a row without an id).</summary>
    public static string? IdOf(IReadOnlyList<object>? items) => items is [IReadOnlyDictionary<string, object?> row] && row.TryGetValue("id", out var id)
        ? Convert.ToString(id, CultureInfo.InvariantCulture)
        : items is [IDictionary plain] && plain.Contains("id") ? Convert.ToString(plain["id"], CultureInfo.InvariantCulture) : null;

    public static async Task RunAsync(ActionExecutor? actions, DataResult result, string culture, IReadOnlyCollection<string> roles, string? userName,
        ILogger? log, CancellationToken ct)
    {
        if (actions is null || result.Status != DataStatus.Ok || result.Opened is not { } key || IdOf(result.Items) is not { Length: > 0 } id) return;
        try
        {
            await actions.RunAsync(key, new ActionInvocation(new Dictionary<string, string?>(StringComparer.Ordinal) { ["id"] = id }, culture, roles, userName),
                "core", ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log?.LogWarning(ex, "The action {Action} after opening row {Id} failed; the row was still shown.", key, id);
        }
    }
}
