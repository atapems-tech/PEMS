namespace PEMS.Web.Helpers;

/// <summary>
/// The record page of a task of the workflow engine, by its business object type. A task of a model flow names its model (m.x), whose record is the model's address; any other type is looked up
/// in the <c>linkTargets</c> the module definitions declare (<see cref="PEMS.Application.Definitions.ModuleSettings.MapAsync"/>: a type to an address holding {id}), so no type is named here. An
/// unknown type gives null (the page shows no link, a link is never guessed). The right to open the target page stays with that page; this class grants nothing.
/// </summary>
public static class WorkflowTaskLinks
{
    public static string? TryGetPath(string? businessObjectType, int id, IReadOnlyDictionary<string, string>? targets)
    {
        if (id <= 0 || string.IsNullOrWhiteSpace(businessObjectType)) return null;
        // SCRUM-1303 (C3): a task of a model flow names its model m.x, whose record is /m/x/{id} (ModelAddresses)
        if (PEMS.Web.Definitions.RecordSql.IsModelKey(businessObjectType, out var modelModule, out var model))
            return PEMS.Web.Definitions.ModelRecords.Address(modelModule, model) + "/" + id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return targets is not null && targets.TryGetValue(businessObjectType, out var address) ? address.Replace("{id}", id.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal) : null;
    }
}
