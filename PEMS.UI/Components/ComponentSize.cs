namespace PEMS.UI.Components;

/// <summary>
/// SCRUM-1217 (guideline 10 section 0.4a): the shared <c>size</c> setting of every component that has a size. Its values are <c>sm</c>, <c>md</c>
/// (the default) and <c>lg</c> in definitions, manifests and tag-helper attributes; C# keeps the <see cref="Size"/> enum. A modal also has
/// <c>xl</c>. Any other name is refused (no aliases: the old small/medium/large and <c>scale</c> are gone).
/// </summary>
public static class ComponentSize
{
    public const string Sm = "sm";
    public const string Md = "md";
    public const string Lg = "lg";
    public const string Xl = "xl";

    /// <summary>The size of a tag-helper attribute or a definition value; empty is <c>md</c>.</summary>
    public static Size Parse(string? name) => name?.Trim() switch
    {
        null or "" or Md => Size.Medium,
        Sm => Size.Small,
        Lg => Size.Large,
        _ => throw new ArgumentException($"size is sm, md or lg, not '{name}'.", nameof(name))
    };

    /// <summary>The size of a modal: sm, md (the default), lg or xl.</summary>
    public static OverlaySize ParseOverlay(string? name) => name?.Trim() switch
    {
        null or "" or Md => OverlaySize.Medium,
        Sm => OverlaySize.Small,
        Lg => OverlaySize.Large,
        Xl => OverlaySize.ExtraLarge,
        _ => throw new ArgumentException($"size is sm, md, lg or xl, not '{name}'.", nameof(name))
    };

    /// <summary>The Bootstrap suffix of a size (<c>-sm</c>, <c>-lg</c>); the default writes none.</summary>
    public static string? Suffix(Size size) => size switch { Size.Small => "-" + Sm, Size.Large => "-" + Lg, _ => null };

    /// <summary>The size class of a Bootstrap family (<c>pagination</c> gives <c>pagination-sm</c>); null for the default size.</summary>
    public static string? Class(string family, Size size) => Suffix(size) is { } suffix ? family + suffix : null;
}
