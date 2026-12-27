using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>One definition a sectioned container gives: an old definition it holds (a page, a form, ...) or its own head given back as the old
/// document.</summary>
/// <param name="Kind">The kind the engines ask for (page, form, data-source, ..., record-type, model, workflow, screen, module).</param>
/// <param name="Key">The key the engines ask for: the old key (a held definition's, or the head's <c>origin.key</c>).</param>
/// <param name="TitleJson">The definition's own title; null when it has none, as the head: then it has that of the container (<see cref="TextsIn"/>).</param>
/// <param name="Version">The held definition's own version; null for the container's version.</param>
/// <param name="Pointer">Where the payload is inside the container's payload (a JSON Pointer), for the problems of its check; empty for the head.</param>
/// <param name="AppKey">The held definition's own appKey when it differs from the container's; null otherwise.</param>
public sealed record SectionedDefinition(string Kind, string Key, string PayloadJson, string? TitleJson, string? DescriptionJson, int? Version, string Pointer,
    string? AppKey = null)
{
    /// <summary>True for the container's own head, false for an old definition it holds.</summary>
    public bool Own => Pointer.Length == 0;

    /// <summary>True for a definition an entry of a readable section gives (<see cref="ModelSections"/>, <see cref="ModelImportSection"/>): its place is the
    /// whole entry, its document is made.</summary>
    public bool Made => !Own && !MenuSection.Holds(this) && DefinitionSections.Parts(Pointer).Count == 2;

    /// <summary>
    /// the title and the description with those of the container where the definition says none: the head and a page have both texts of the container, any
    /// other definition is described by its title. A menu has no texts of its own to describe.
    /// </summary>
    public (string? Title, string? Description) TextsIn(string? title, string? description)
        => TitleJson is not null || MenuSection.Holds(this) ? (TitleJson ?? title, DescriptionJson)
            : (title, DescriptionJson ?? (Own || Kind == "page" ? description : title));

    /// <summary>The definition as an entry of a member section.</summary>
    public JsonObject Entry()
    {
        var entry = new JsonObject { ["version"] = Version ?? 1 };
        if (TitleJson is not null) entry["title"] = JsonNode.Parse(TitleJson);
        if (DescriptionJson is not null) entry["description"] = JsonNode.Parse(DescriptionJson);
        if (AppKey is not null) entry["appKey"] = AppKey;
        entry["payload"] = JsonNode.Parse(PayloadJson);
        return entry;
    }

    /// <summary>The place in the container of a pointer into this definition's document (a menu section is written in another shape, so its pointers are
    /// translated: <see cref="MenuSection"/>).</summary>
    public string At(string pointer) => MenuSection.Holds(this) ? MenuSection.ToSection(this, pointer) : Made ? Pointer : Pointer + pointer;

    /// <summary>The reverse of <see cref="At"/>: the pointer into this definition's document of a place in the container at or under
    /// <see cref="Pointer"/>.</summary>
    public string Inside(string place) => MenuSection.Holds(this) ? MenuSection.ToItems(this, place) : Made ? "" : place[Pointer.Length..];
}

/// <summary>A place of a container that nothing reads (<see cref="DefinitionSections.Unread"/>): a whole section, or an unknown property inside a read
/// one.</summary>
public sealed record UnreadPlace(string Pointer, string Name, bool Section);

/// <summary>What <see cref="DefinitionSections.Expand"/> found in one container: the definitions it gives, and what is wrong with its sections.</summary>
public sealed record SectionedContainer(string Kind, string Key, IReadOnlyList<SectionedDefinition> Definitions, IReadOnlyList<DefinitionFieldError> Problems);
