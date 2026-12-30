using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>One definition a sectioned container gives: an old definition it holds (a page, a form,...) or its own head given back as the old
/// document.</summary>
public sealed record SectionedDefinition(string Kind, string Key, string PayloadJson, string? TitleJson, string? DescriptionJson, int? Version, string Pointer,
    string? AppKey = null)
{
    /// <summary>The definition inside the container that gives this one (a workflow of a model, a screen of a module); null when the container itself does. The
    /// <see cref="Pointer"/> is a place in that inner definition then.</summary>
    public Nest? Nest { get; init; }

    /// <summary>True for an inner definition that says nothing of itself (a screen with only pages and forms), so it has no head: the document is all of
    /// it. The engines never ask for it; the editor finds it by its name.</summary>
    public bool Whole { get; init; }

    /// <summary>As the inner definition of <paramref name="entry"/> gives it, with the texts of that entry where it has none.</summary>
    public SectionedDefinition In(Nest nest, JsonObject entry)
    {
        var (title, description) = TextsIn(entry["title"]?.ToJsonString(), entry["description"]?.ToJsonString());
        return this with { Nest = nest, TitleJson = title, DescriptionJson = description };
    }

    /// <summary>The kind and key of the definition whose part this is: the inner one, or the row (<paramref name="kind"/>, <paramref name="key"/>).</summary>
    public (string Kind, string Key) OwnerIn(string kind, string key) => Nest is null ? (kind, key) : (Nest.Kind, Nest.Key);

    /// <summary>The place in the row.</summary>
    public string Place => Nest?.At + Pointer;

    /// <summary>True for the container's own head, false for an old definition it holds.</summary>
    public bool Own => Pointer.Length == 0;

    /// <summary>True for a definition an entry of a readable section gives (<see cref="ModelSections"/>, <see cref="ModelImportSection"/>): its place is the
    /// whole entry, its document is made.</summary>
    public bool Made => !Own && !MenuSection.Holds(this) && DefinitionSections.Parts(Pointer).Count == 2;

    /// <summary>The title and the description with those of the container where the definition says none: the head and a page have both texts of the container,
    /// any other definition is described by its title.</summary>
    public (string? Title, string? Description) TextsIn(string? title, string? description)
        => TitleJson is not null || MenuSection.Holds(this) ? (TitleJson ?? title, DescriptionJson)
            : (title, DescriptionJson ?? (Own || Kind == "page" ? description : title));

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
    public string At(string pointer)
        => Nest?.At + (MenuSection.Holds(this) ? MenuSection.ToSection(this, pointer) : Made ? Pointer : Pointer + (pointer.Length > 1 ? Section : "") + pointer);

    // the head of a screen is its own section; any other head is read from several, and a finding in it keeps the pointer into its document
    private string Section => Own && !Whole && Kind == DefinitionSections.Screen ? "/" + Kind : "";

    /// <summary>The reverse of <see cref="At"/>: the pointer into this definition's document of a place in the container at or under
    /// <see cref="Place"/>.</summary>
    public string Inside(string place)
    {
        place = place[(Nest?.At.Length ?? 0)..];
        if (Section.Length > 0 && place.StartsWith(Section + "/", StringComparison.Ordinal)) place = place[Section.Length..];
        return MenuSection.Holds(this) ? MenuSection.ToItems(this, place) : Made ? "" : place[Pointer.Length..];
    }
}

/// <summary>A place of a container that nothing reads (<see cref="DefinitionSections.Unread"/>): a whole section, or an unknown property inside a read
/// one.</summary>
public sealed record UnreadPlace(string Pointer, string Name, bool Section);

/// <summary>What <see cref="DefinitionSections.Expand"/> found in one container: the definitions it gives, and what is wrong with its sections.</summary>
public sealed record SectionedContainer(string Kind, string Key, IReadOnlyList<SectionedDefinition> Definitions, IReadOnlyList<DefinitionFieldError> Problems);
