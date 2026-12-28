using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1417: which module each shipped definition belongs to, and what a module that ships switched off takes with it. The surface world reads every module switched on, so it cannot see a
/// page that lost its model with another module; these tests ask the package itself. Pure: no database.
/// </summary>
public sealed class ModuleContentsShippedTests
{
    private static readonly IReadOnlyList<StoredContainer> Containers = new[] { DefinitionSections.Model, DefinitionSections.Flow, DefinitionSections.Screen, DefinitionSections.Module }
        .SelectMany(kind => Directory.EnumerateFiles(Path.Combine(ShippedDefinitions.Folder, kind, "core"), "*.json").Select(Path.GetFileNameWithoutExtension)
            .Select(key => new StoredContainer(kind, key!, "core", 1, ShippedDefinitions.ContainerPayload(kind, key!).ToJsonString(), null))).ToList();

    private static readonly DefinitionSectionIndex Package = DefinitionSectionIndex.Build(Containers);

    private static readonly IReadOnlyList<string> Off = ModuleSwitch.DisabledOf(Package.List(ModuleSwitch.Kind));

    private static bool IsOff(HeldDefinition held) => Off.Contains(held.Definition.Module, StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void A_module_lists_only_containers_whose_key_starts_with_another_module_and_every_container_has_one_module()
    {
        var modules = Containers.Where(c => c.Kind == DefinitionSections.Module).Select(c => c.Key).ToHashSet(StringComparer.Ordinal);
        var shipped = Containers.Select(c => (c.Kind, c.Key)).ToHashSet();
        var listed = Containers.Where(c => c.Kind == DefinitionSections.Module).SelectMany(c => ModuleContents.Lists.SelectMany(list =>
            (JsonNode.Parse(c.PayloadJson)!["contents"]?[list.Key] as JsonArray ?? []).Select(key => (Module: c.Key, Item: (Kind: list.Value, Key: (string)key!))))).ToList();
        Assert.NotEmpty(listed);
        Assert.All(listed, l => Assert.Contains(l.Item, shipped));
        Assert.All(listed, l => Assert.NotEqual(l.Module, l.Item.Key.Split('.')[0]));
        Assert.Equal(listed.Count, listed.Select(l => l.Item).Distinct().Count());
        Assert.All(shipped, c => Assert.Contains(c.Key.Split('.')[0], modules));
    }

    [Fact]
    public void Nothing_of_a_module_that_ships_on_uses_a_model_of_one_that_ships_off()
    {
        Assert.NotEmpty(Off);
        var hidden = Package.All.Where(h => IsOff(h) && h.ContainerKind == DefinitionSections.Model).Select(h => h.ContainerKey)
            .ToHashSet(StringComparer.Ordinal);
        Assert.NotEmpty(hidden);
        var broken = Package.All.Where(h => !IsOff(h) && h.Definition.Kind != DefinitionSections.Module)
            .SelectMany(h => ModelsOf(JsonNode.Parse(h.Definition.PayloadJson)).Where(hidden.Contains).Distinct().Select(model => $"{h.Definition.Kind} {h.Definition.Key} uses {model}"));
        Assert.Empty(broken);
    }

    /// <summary>The settings that name a model, and every text that is the address of a model.</summary>
    private static IEnumerable<string> ModelsOf(JsonNode? node, string? name = null) => node switch
    {
        JsonObject o => o.SelectMany(p => ModelsOf(p.Value, p.Key)),
        JsonArray a => a.SelectMany(item => ModelsOf(item, name)),
        JsonValue v when v.TryGetValue<string>(out var text) && (name is "model" or "recordType" or "target" || Slug.TryParseKey(SlugKinds.Model, text, out _, out _, out _)) => [text],
        _ => [],
    };

    [Fact]
    public void A_screen_belongs_to_the_module_that_lists_it_not_to_the_one_its_key_starts_with()
    {
        var moved = Package.All.Where(h => h.ContainerKind != DefinitionSections.Module && h.Definition.Module != h.ContainerKey.Split('.')[0]).ToList();
        Assert.Contains(moved, h => h is { ContainerKey: "core.definition-studio", Definition: { Kind: "page", Module: "definition-studio" } });
        Assert.Contains(moved, h => h.ContainerKind == DefinitionSections.Model);
    }
}
