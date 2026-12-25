using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>A definition a customer changed in a row (<c>Mine</c> null: they removed it), and the container that holds it in this version of the product.</summary>
public sealed record MovedMember(string Kind, string Key, SectionedDefinition? Mine, HeldDefinition Now);

/// <summary>What a run did with them, each as "container kind key: old kind key": the ones that are now a change of the customer in their new container, and the ones that could not be, with the reason.</summary>
public sealed record MovedMembersResult(IReadOnlyList<string> Carried, IReadOnlyList<string> Left);

/// <summary>
/// SCRUM-1397: a new version of the product may hold a definition in another container than before (a page of a screen moves into its model). What a customer changed in it moves along: it is put
/// into the new container as if they had changed it there, so <see cref="DefinitionMembers.Upgrade"/> keeps it from then on. Pure: the definition store calls it after it shipped the package.
/// </summary>
public static class MovedMembers
{
    /// <summary>The definitions of a row that <paramref name="product"/>, the containers of the package, holds elsewhere and that the customer changed since <paramref name="shippedJson"/>.</summary>
    public static IReadOnlyList<MovedMember> Changed(StoredContainer row, string? shippedJson, DefinitionSectionIndex product)
        => DefinitionMembers.Changed(row.Kind, row.Key, shippedJson, row.PayloadJson).Select(c => (Mine: c.After, Was: (c.After ?? c.Before)!))
            .Select(c => (c.Mine, c.Was, Now: Elsewhere(row, c.Was, product))).Where(m => m.Now is not null)
            // a row of an old kind is the definition itself: its title is the row's
            .Select(m => new MovedMember(m.Was.Kind, m.Was.Key, m.Mine is { TitleJson: null } own ? own with { TitleJson = row.TitleJson, DescriptionJson = row.DescriptionJson } : m.Mine, m.Now!)).ToList();

    /// <summary>The other container of <paramref name="product"/> that holds <paramref name="definition"/> of the row; null when it is the row's own still, or nobody's.</summary>
    public static HeldDefinition? Elsewhere(StoredContainer row, SectionedDefinition definition, DefinitionSectionIndex product)
        => product.Find(definition.Kind, definition.Key, definition.AppKey ?? row.AppKey) is { } now && (now.ContainerKind, now.ContainerKey, now.ContainerAppKey) != (row.Kind, row.Key, row.AppKey) ? now : null;

    /// <summary>
    /// Puts the customer's <paramref name="mine"/> in place of the product's in <paramref name="container"/>, with its title. Answers why it cannot be, or null: a change made in the new container
    /// itself stays, and a form keeps to the rules of an update (<see cref="DefinitionMembers.OwnershipConflicts"/>).
    /// </summary>
    public static string? Put(string kind, string key, JsonObject container, JsonObject shipped, SectionedDefinition mine)
    {
        if (DefinitionSections.Locate(kind, key, container, mine.Kind, mine.Key) is not { } there || DefinitionSections.Locate(kind, key, shipped, mine.Kind, mine.Key) is not { } product)
            return "it was taken out of its new container.";
        if (!DefinitionMembers.SameJson(there.PayloadJson, product.PayloadJson) && !DefinitionMembers.SameJson(there.PayloadJson, mine.PayloadJson))
            return "it was changed in its new container too, and that change stays.";
        if (JsonNode.Parse(mine.PayloadJson) is not JsonObject payload) return "it is not a JSON object.";
        if (DefinitionSections.Replace(kind, container, there, payload) is { } problem) return problem;
        if (mine.TitleJson is { } title && DefinitionSections.Locate(kind, key, container, mine.Kind, mine.Key) is { } placed) DefinitionMembers.Retitle(container, placed, title, mine.DescriptionJson);
        return DefinitionMembers.OwnershipConflicts(kind, null, container, shipped).Where(c => mine.Kind == "form" && c.Form == mine.Key)
            .Select(c => $"field '{c.Conflict.Field}': {c.Conflict.Message}").FirstOrDefault();
    }

    /// <summary>The row without the members <paramref name="product"/> holds elsewhere; null when nothing but its place in the menu is left of it, and the row itself when nothing moved.</summary>
    public static string? Rest(StoredContainer row, DefinitionSectionIndex product)
    {
        if (JsonNode.Parse(row.PayloadJson) is not JsonObject rest) return row.PayloadJson;
        var held = DefinitionSections.Expand(row.Kind, row.Key, rest).Definitions;
        var moved = held.Where(d => Elsewhere(row, d, product) is not null).ToList();
        if (moved.Count == 0) return row.PayloadJson;
        if (held.Except(moved).All(MenuSection.Holds)) return null;
        foreach (var member in moved.Where(d => !d.Own))
        {
            var section = member.Pointer.Split('/')[1];
            if (rest[section] is JsonObject entries && entries.Remove(member.Key) && entries.Count == 0) rest.Remove(section);
        }
        return rest.ToJsonString();
    }
}
