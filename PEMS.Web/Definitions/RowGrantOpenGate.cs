using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// SCRUM-1312: a page may name a row grant source ("grant": "staged-import.read"); it then opens only for a user that source grants at least one value, so the page follows the same
// decision as the rows its parts read (RecordRowAccess). The definition pipeline asks it after the page's permission (IDefinitionOpenGate), so the page host and the surface decide alike.
// A source that is not registered opens the page to nobody (fail closed).

/// <summary>SCRUM-1312: the open gate of a page that names a row grant source in <see cref="Property"/>.</summary>
public sealed class RowGrantOpenGate(IServiceScopeFactory scopes) : IDefinitionOpenGate
{
    public const string Property = "grant";

    public async Task<bool> MayOpenAsync(string kind, string key, JsonNode payload, IReadOnlyCollection<string> roles, CancellationToken ct = default)
    {
        if (kind != "page" || payload is not JsonObject root || root[Property] is null) return true;
        if (EntityJson.Str(root[Property]) is not { } name) return false;
        using var scope = ActionScope.Open(scopes);
        var source = scope.ServiceProvider.GetServices<IRowGrantSource>().FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.Ordinal));
        return source is not null && (await source.GrantedAsync(scope.ServiceProvider, roles, ct)).Count > 0;
    }
}
