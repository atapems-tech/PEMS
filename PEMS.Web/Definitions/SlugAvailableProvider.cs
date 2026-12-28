using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>The slug check as a grid data source, so any form reaches it by address: <c>GET
/// /d/slug-available?f.kind=eq:field&amp;f.module=eq:m&amp;f.model=eq:x&amp;f.slug=eq:due-date</c>.</summary>
public sealed class SlugAvailableProvider(IServiceScopeFactory scopes) : DefinitionHandler(ProviderKey), IGridDataProvider
{
    public const string ProviderKey = "slug-available";

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IDefinitionStore>();
        var query = QueryOf(request);
        var definitions = scope.ServiceProvider.GetService<IDefinitionService>();   // siblings that exist only as drafts count too
        var check = await new SlugAvailability(store, definitions is null ? null : new DefinitionSlugDrafts(definitions)).CheckAsync(query, ct);
        IReadOnlyList<object> rows = [Row(check, request.Culture)];
        return (rows, 1);
    }

    /// <summary>The inputs of the check from the grid filters of the request (<c>eq</c> and plain filters; at most 200 slugs in taken).</summary>
    public static SlugQuery QueryOf(GridDataRequest request)
    {
        string? Value(string name) => request.Grid.Filters.FirstOrDefault(f => string.Equals(f.Field, name, StringComparison.OrdinalIgnoreCase)
            && f.Op is "eq" or "")?.Value is { } v && v.Trim().Length > 0 ? v.Trim() : null;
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
