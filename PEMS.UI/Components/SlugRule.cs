using PEMS.UI.Abstractions;

namespace PEMS.UI.Components;

/// <summary>SCRUM-1251: which fields are slug fields. The slug itself is made by <c>PemsSlug.make</c> (pems-slug.js) in the page and <c>Slug.FromName</c>
/// on the server.</summary>
public static class SlugRule
{
    /// <summary>A text field that is a slug field (<see cref="FieldDescriptor.SlugFrom"/>, <see cref="FieldDescriptor.SlugCheck"/> or
    /// <see cref="FieldDescriptor.SlugFrozen"/>).</summary>
    public static bool IsSlugField(FieldDescriptor d) => d.Kind == FieldKind.Text && !d.Hidden
        && (!string.IsNullOrEmpty(d.SlugFrom) || d.SlugCheck is not null || d.SlugFrozen);
}

/// <summary>SCRUM-1251: the library texts of a slug field that names none.</summary>
public static class SlugTexts
{
    /// <summary>Under a published (frozen) slug.</summary>
    public static TranslatableText Frozen => DefaultTexts.Text("ui.slug.frozen");

    /// <summary>When the slug is taken among its siblings: <c>{0}</c> the taken slug, <c>{1}</c> the free one used instead.</summary>
    public static TranslatableText Taken => DefaultTexts.Text("ui.slug.taken");
}
