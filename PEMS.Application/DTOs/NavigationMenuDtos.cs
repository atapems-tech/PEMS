namespace PEMS.Application.DTOs;

/// <summary>The default of a system item of the sidebar.</summary>
public sealed record NavigationMenuItemDefinition(
    string Key,
    string? ParentKey,
    string Kind,
    int SortOrder,
    string TitleKey,
    string? Icon,
    string VisibilityRule,
    string? Area = null,
    string? Controller = null,
    string? Action = null,
    string? ExternalPath = null,
    bool OpenInNewTab = false,
    bool IsDefaultForController = false,
    string? ExtraActiveControllers = null,
    string? ActiveArea = null,
    string? BadgeKey = null,
    string? TitleEn = null,
    string? TitleFa = null,
    bool HiddenByDefault = false);   // B12: inserted switched off (IsActive false); after that the administrator owns it

/// <summary>What an administrator may edit: only the fields that belong to the administrator.</summary>
public sealed class NavigationMenuItemEditInput
{
    public string Key { get; set; } = "";
    public string? ParentKey { get; set; }
    public string? TitleEn { get; set; }
    public string? TitleFa { get; set; }
    public string? Icon { get; set; }
    public string? BadgeKey { get; set; }
    public bool IsActive { get; set; } = true;
    public string? RowVersion { get; set; }
}

/// <summary>A link an administrator adds: only to an existing path of this site, with an existing permission or none (Always).</summary>
public sealed class NavigationMenuCustomLinkInput
{
    public string ParentKey { get; set; } = "";
    public string TitleEn { get; set; } = "";
    public string TitleFa { get; set; } = "";
    public string? Icon { get; set; }
    public string? Area { get; set; }
    public string Controller { get; set; } = "";
    public string Action { get; set; } = "Index";
    public string? RequiredPermission { get; set; }
}

/// <summary>The result of a menu action; Error is a localization key.</summary>
public sealed record NavigationMenuResult(bool Success, string? Error = null)
{
    public static NavigationMenuResult Ok() => new(true);
    public static NavigationMenuResult Fail(string errorKey) => new(false, errorKey);
}
