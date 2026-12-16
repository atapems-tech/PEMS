using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Seed;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1231: an old address resolves through the route table built from the shipped definitions (the rows of the route list and the naming rule over the shipped
/// page and form names), so a test asks where an old address leads without knowing whether a row or the rule serves it.
/// </summary>
public static class ShippedRouteTable
{
    private static readonly Lazy<RouteTable> Table = new(() => new RouteTable(new FolderStore(Path.Combine(AppContext.BaseDirectory, SystemDefinitionSeeder.FolderName))));

    /// <summary>The target of an old address (no leading slash needed), or null.</summary>
    public static string? Resolve(string oldAddress)
        => Table.Value.MatchAsync("/" + oldAddress.TrimStart('/'), null).GetAwaiter().GetResult()?.Location;

    /// <summary>Every row of the shipped route definitions, single or list.</summary>
    public static IEnumerable<JsonObject> Rows()
    {
        foreach (var shipped in PEMS.Tests.TestSupport.ShippedDefinitions.All("route", PEMS.Tests.TestSupport.ShippedDefinitions.Copy))   // SCRUM-1313: its own file or its container
            foreach (var row in RouteDefinitionKind.Rows(PEMS.Tests.TestSupport.ShippedDefinitions.Payload("route", shipped.Key, PEMS.Tests.TestSupport.ShippedDefinitions.Copy)))
                yield return row;
    }

    private sealed class FolderStore(string folder) : IDefinitionStore
    {
        private readonly Dictionary<string, IReadOnlyList<PublishedDefinition>> _byKind = new(StringComparer.Ordinal);

        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult(List(kind).FirstOrDefault(d => d.Key == key));

        public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult(List(kind));

        private IReadOnlyList<PublishedDefinition> List(string kind)
        {
            lock (_byKind)
            {
                if (_byKind.TryGetValue(kind, out var list)) return list;
                // SCRUM-1313: every definition of the kind, its own file or held in a container
                list = PEMS.Tests.TestSupport.ShippedDefinitions.All(kind, folder).Select(f =>
                {
                    var doc = f.Envelope;
                    var payload = doc["payload"]!.ToJsonString();
                    return new PublishedDefinition(kind, (string)doc["key"]!, "core", 1, payload, payload.GetHashCode().ToString());
                }).ToList();
                if (kind == "page") list = PageDetails.WithDerived(list);   // SCRUM-1241: the details pages the list pages hold, as the runtime store serves them
                return _byKind[kind] = list;
            }
        }
    }
}
