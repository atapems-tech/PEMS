namespace PEMS.Web.Helpers;

/// <summary>
/// The record page of a waiting step: of a flow beside a record the address the <c>linkTargets</c> of the module definitions give it
/// (<see cref="PEMS.Application.Definitions.ModuleSettings.MapAsync"/>: a flow to an address holding {id}), of the flow of a model the address of its
/// record. Null when neither knows it: the page shows no link, a link is never guessed. The right to open the target page stays with that page; this class
/// grants nothing.
/// </summary>
public static class WorkflowTaskLinks
{
    public static string? TryGetPath(string? recordType, int id, IReadOnlyDictionary<string, string>? targets, string? flow = null)
    {
        if (id <= 0) return null;
        var record = id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (flow is not null) return targets?.GetValueOrDefault(flow)?.Replace("{id}", record, StringComparison.Ordinal);
        return PEMS.Web.Definitions.RecordSql.IsModelKey(recordType ?? "", out var module, out var model)
            ? PEMS.Web.Definitions.ModelRecords.Address(module, model) + "/" + record : null;
    }
}
