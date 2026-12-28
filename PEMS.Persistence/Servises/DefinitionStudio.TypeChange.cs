using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using static PEMS.Persistence.Services.KindDesigner;

namespace PEMS.Persistence.Services;

/// <summary>
/// SCRUM-1419: another type for a published field. The engine counts the values (<see cref="IFieldTypeChanges"/>) and converts the column at publish; here
/// the draft gets the new type and declares what becomes of the values. The forms ask <c>CheckTypeChange</c>, show <c>TypeChange</c> and save with
/// <c>SaveTypeChange</c>.
/// </summary>
public sealed partial class DefinitionStudio
{
    private const string NotPublished = "The field is not published yet: "
        + "change its type in its own form." + " | این فیلد هنوز منتشر نشده است: نوع آن را در فرم خودش تغییر دهید.";

    public async Task<List<TypeChangeRow>> TypeChangeAsync(string reference, string field, string to, string? target = null)
    {
        if (await ServedDefinitions.FindAsync(definitions, reference) is not { } served) return [];
        var (module, model) = Address(served.Row.Key);
        return (await changes.TypeChangeAsync(reference, field, to, target: Clean(target)))
            .Select(c => new TypeChangeRow(reference, module, model, field, c.From, to, target ?? "", c.Rows, c.Fitting, c.NotFitting,
                string.Join("\n", c.Samples), string.Join("\n", c.UsedIn))).ToList();
    }

    public async Task<(bool Success, string? Error)> CheckTypeChangeAsync(string reference, string field, string to, string? target = null)
        => await changes.TypeChangeAsync(reference, field, to, target: Clean(target)) is not [var change] ? (false, NotPublished)
            : (change.Problem is null, change.Problem);

    public Task<(bool Success, string? Error)> SaveTypeChangeAsync(string reference, string field, string to, string values,
        string actor, string? target = null)
        => ServedDefinitions.EditAsync(definitions, reference, actor, $"Designer: type of {field}", (root, published) =>
        {
            if (BySlug(root["fields"] as JsonArray ?? [], field) is not { } item) return Gone;
            return published is not null && BySlug(published["fields"] as JsonArray ?? [], field) is { } was
                ? Retype(root, published, item, was, to, Clean(target), Clean(values)) : NotPublished;
        });
}
