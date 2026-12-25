using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2, P7): the flows a help picture can be drawn from, as options: <c>{ "kind": "provider", "provider": "flow-options" }</c>. One option per published flow (value
/// <c>module|flow</c>). It takes no parameter; the data source definition names who may read it.
/// </summary>
public sealed class FlowOptionsProvider(IServiceScopeFactory scopes) : IDataSourceProvider
{
    public string Key => "flow-options";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(System.Text.Json.Nodes.JsonObject? parameters)
        => parameters is { Count: > 0 } ? [new("/" + parameters.First().Key, "unknown-property", "Def_Err_UnknownProperty", "flow-options takes no parameter.")] : [];

    /// <summary>The options of the flows with the addresses <paramref name="flowKeys"/>, in the order they are offered. Pure.</summary>
    public static IReadOnlyList<FieldOption> Options(IEnumerable<string> flowKeys)
        => flowKeys.Where(k => RecordSql.IsModelKey(k, out _, out _)).Order(StringComparer.Ordinal).Select(k => k.Split('.', 2))
            .Select(k => new FieldOption { Value = k[0] + "|" + k[1], Label = TranslatableText.Literal(k[0] + " / " + k[1]) }).ToList();

    public async Task<IReadOnlyList<FieldOption>> LoadAsync(DataSourceRequest request, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var published = await scope.ServiceProvider.GetRequiredService<IDefinitionStore>().ListPublishedAsync(SlugKinds.Workflow, "core", ct);
        return Options(published.Where(p => ModelFlow.Parse(p.Key, p.PayloadJson) is not null).Select(p => p.Key));
    }
}
