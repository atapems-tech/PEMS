using PEMS.Application.Definitions;
using PEMS.Application.DTOs;
using PEMS.Web.Navigation;

namespace PEMS.Tests.TestSupport;

/// <summary>SCRUM-1387: the side menu the shipped definitions make (the submenus of the modules, the places of the models and screens), as the start of the application writes it.</summary>
public static class ShippedMenu
{
    private static readonly Lazy<IReadOnlyList<NavigationMenuItemDefinition>> Items = new(() => SidebarMenuSync.ItemsAsync(new Files(), null).GetAwaiter().GetResult());

    public static IReadOnlyList<NavigationMenuItemDefinition> All => Items.Value;

    /// <summary>Everything under the entry, in no particular order.</summary>
    public static IReadOnlyList<NavigationMenuItemDefinition> Under(string key) => All.Where(d => d.ParentKey == key).SelectMany(d => new[] { d }.Concat(Under(d.Key))).ToList();

    private sealed class Files : IDefinitionStore
    {
        private static PublishedDefinition Published(PEMS.Persistence.Definitions.ShippedFileDefinition d)
            => new(d.Kind, d.Key, d.AppKey, 1, d.PayloadJson, "h", d.Envelope["title"]?.ToJsonString());

        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult(ShippedDefinitions.Find(kind, key) is { } found ? Published(found) : null);

        public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<PublishedDefinition>>(ShippedDefinitions.All(kind).Select(Published).ToList());
    }
}
