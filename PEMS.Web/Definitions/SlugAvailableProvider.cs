using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1252 (design §3.4d rule 3): the slug check as a grid data source, so any form reaches it by address: <c>GET /d/slug-available?f.kind=eq:field&amp;f.module=eq:m&amp;f.model=eq:x&amp;f.slug=eq:due-date</c>.
/// Inputs (grid filters, <c>eq:</c> or plain): kind, module, model, parent (the field of a choice), slug, name (the English name, used when slug is empty), self (the item's own slug when it is
/// edited), taken (comma-separated slugs of siblings only the form has). One row: <c>slug</c>, <c>available</c>, <c>suggestion</c> (the first free slug), <c>problem</c> and <c>message</c> (in the
/// language of the request). The data source definition decides who may ask. SCRUM-1265: the siblings are the published definitions and those that exist only as drafts.
/// </summary>
public sealed class SlugAvailableProvider(IServiceScopeFactory scopes) : IGridDataProvider
{
    public const string ProviderKey = "slug-available";

    public string Key => ProviderKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IDefinitionStore>();
        var query = QueryOf(request);
        var definitions = scope.ServiceProvider.GetService<IDefinitionService>();   // SCRUM-1265: siblings that exist only as drafts count too
        var check = await new SlugAvailability(store, definitions is null ? null : new DefinitionSlugDrafts(definitions)).CheckAsync(query, ct);
        IReadOnlyList<object> rows = [Row(check, request.Culture)];
        return (rows, 1);
    }

    /// <summary>The inputs of the check from the grid filters of the request (<c>eq</c> and plain filters; at most 200 slugs in taken).</summary>
    public static SlugQuery QueryOf(GridDataRequest request)
    {
        string? Value(string name) => request.Grid.Filters.FirstOrDefault(f => string.Equals(f.Field, name, StringComparison.OrdinalIgnoreCase) && f.Op is "eq" or "")?.Value is { } v && v.Trim().Length > 0 ? v.Trim() : null;
        var taken = Value("taken")?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(200).ToList();
        return new SlugQuery(Value("kind") ?? "", Value("module"), Value("model"), Value("parent"), Value("slug"), Value("name"), Value("self"), taken);
    }

    /// <summary>The answer row; the message in the language of the request.</summary>
    public static Dictionary<string, object?> Row(SlugCheck check, string culture)
    {
        var (fa, en) = check.Message;
        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["slug"] = check.Slug, ["available"] = check.Available, ["suggestion"] = check.Suggestion, ["problem"] = check.ProblemCode,
            ["message"] = culture.StartsWith("fa", StringComparison.OrdinalIgnoreCase) ? fa : en,
        };
    }
}
