using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2c, Tasks): <c>transition-options</c>, the steps of a record's workflow it may take now as the options of a select (a "move to" field):
/// <c>{ "kind": "provider", "provider": "transition-options", "parameters": { "recordType": "example.item" } }</c>, asked with the request parameter <c>id</c> (the form field's <c>optionsArgs</c>).
/// The steps are those the <c>model-workflow</c> provider offers the user (its actions part: the flow of the record's scope, the rights and the gates included). The label is the status the
/// step goes to; the value is that status's id for a flow whose statuses are rows (the posted <c>to</c>), else the step's own name. A record the reader may not see has no options.
/// </summary>
public sealed class ModelTransitionOptionsProvider(IServiceScopeFactory scopes) : IDataSourceProvider, IAccessGate<DataSourceRequest>
{
    public string Key => "transition-options";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public Task<bool> MayAsync(DataSourceRequest request, CancellationToken ct) => RecordAccess.MayReadAsync(scopes, request.Parameters, request.Roles, ct);

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
        => RecordSql.IsModelKey(EntityJson.Str(parameters?["recordType"]), out _, out _) ? [] : [new("/recordType", "required", "Def_Err_Required", "parameters.recordType is the address of a model (module.model) with a workflow.")];

    /// <summary>The option of one step row of the workflow provider: the id of the status a rows flow goes to (the step name is <c>s{from}-s{to}</c>), else the step name; the label is the target status.</summary>
    public static FieldOption? Option(IReadOnlyDictionary<string, object?> action)
    {
        var step = action.GetValueOrDefault("actionType") as string;
        if (step is null) return null;
        var value = step.Split('-') is { Length: 2 } parts && ModelFlowRows.StatusId(parts[0]) is not null && ModelFlowRows.StatusId(parts[1]) is { } to ? to.ToString(CultureInfo.InvariantCulture) : step;
        return new FieldOption { Value = value, Label = TranslatableText.Literal(action.GetValueOrDefault("target") as string ?? action.GetValueOrDefault("label") as string ?? value) };
    }

    public async Task<IReadOnlyList<FieldOption>> LoadAsync(DataSourceRequest request, CancellationToken ct)
    {
        if (request.Query?.GetValueOrDefault("id") is not { Length: > 0 } id) return [];
        var grid = GridRequest.FromQuery([new("f.id", id), new("f.part", "actions")]);
        try
        {
            var (items, _) = await new ModelWorkflowProvider(scopes).QueryAsync(new GridDataRequest(grid, request.Culture, request.Roles, request.UserName, request.Parameters), ct);
            return items.OfType<Dictionary<string, object?>>().Select(Option).OfType<FieldOption>().ToList();
        }
        catch (UnauthorizedAccessException) { return []; }
    }
}
