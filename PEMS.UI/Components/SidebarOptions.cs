namespace PEMS.UI.Components;

// B12 (SCRUM-1142, audit G10): the product sidebar is a registered component. The menu is data (menu definitions, synced into NavigationMenuItems); the host
// builds the nodes the current user may see (titles already in the user's language: the localizer key or the administrator's title) and passes them here.
// The markup is the one of the former _DynamicSidebarMenu.cshtml: accordion sections, subheadings, links, icons, badges, the icon rail and keyboard behaviour
// (pems-sidebar.js), so the look does not change.

/// <summary>One sidebar node: a section (accordion), a subheading or a link.</summary>
public sealed record SidebarNodeOptions
{
    /// <summary>The stable menu key (written as <c>data-nav-key</c>; the section id is made from it).</summary>
    public string Key { get; init; } = "";
    /// <summary>section, subheading or link.</summary>
    public string Kind { get; init; } = "link";
    /// <summary>The text the menu shows, already resolved for the current user and language (menu data, not component text).</summary>
    public string Title { get; init; } = "";
    /// <summary>A Bootstrap icon class such as <c>bi-gear</c>.</summary>
    public string? Icon { get; init; }
    public string? Href { get; init; }
    public bool NewTab { get; init; }
    /// <summary>The current page (a link), or a section that holds it (opened).</summary>
    public bool Active { get; init; }
    /// <summary>The badge key sidebar-badges.js fills (<c>data-nav-badge</c>); none when empty.</summary>
    public string? Badge { get; init; }
    /// <summary>The Bootstrap colour of the badge (primary, danger, warning ...).</summary>
    public string BadgeTone { get; init; } = "primary";
    public IReadOnlyList<SidebarNodeOptions> Children { get; init; } = [];

    public bool IsSection => string.Equals(Kind, "section", StringComparison.OrdinalIgnoreCase);
    public bool IsSubheading => string.Equals(Kind, "subheading", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Inputs of <see cref="PemsSidebar"/>.</summary>
public sealed record SidebarOptions : FrameOptions
{
    /// <summary>The id of the nav element (the layout's toggle and the sidebar search find it by this id).</summary>
    public string Id { get; init; } = "pemsSidebar";
    public IReadOnlyList<SidebarNodeOptions> Items { get; init; } = [];

    /// <summary>The id of a section's collapsible body: <c>sec-</c> and the key with every character that is not a letter or digit as <c>-</c>.</summary>
    public static string SectionId(string key) => "sec-" + new string(key.Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray());
    /// <summary>The shared css setting: extra classes after the component's own.</summary>
    public string? Css { get; init; }
}
