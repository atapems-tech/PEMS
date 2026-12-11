using System.Text;
using System.Text.RegularExpressions;
using PEMS.UI.Abstractions;

namespace PEMS.UI.Components;

/// <summary>
/// SCRUM-1251 (redesign §3.4d): the slug made from an English name, the C# twin of <c>PemsSlug.make</c> in pems-slug.js. Both run the cases of
/// <c>tools/js-tests/slug-cases.json</c>, so the page and the server make the same slug. The rule: A-Z lowercased, every run of characters other than
/// a-z and 0-9 one <c>-</c>, no dash at either end, a letter (<see cref="Lead"/>) first when it starts with a digit, cut to <see cref="MaxLength"/>
/// (and no dash left at the cut). Only ASCII letters are lowercased, so no culture or Unicode case rule can make the two sides differ.
/// </summary>
public static partial class SlugRule
{
    public const int MaxLength = 60;
    /// <summary>The letter put first when the name starts with a digit (<c>2026 plan</c> gives <c>x2026-plan</c>; the same letter as the server's slug library, SCRUM-1252).</summary>
    public const char Lead = 'x';

    public static string Make(string? name)
    {
        if (string.IsNullOrEmpty(name)) return "";
        var slug = new StringBuilder(name.Length);
        var gap = false;
        foreach (var raw in name)
        {
            var c = raw is >= 'A' and <= 'Z' ? (char)(raw + ('a' - 'A')) : raw;
            if (c is (>= 'a' and <= 'z') or (>= '0' and <= '9'))
            {
                if (gap && slug.Length > 0) slug.Append('-');
                slug.Append(c);
                gap = false;
            }
            else gap = true;
        }
        var s = slug.ToString();
        if (s.Length > 0 && char.IsAsciiDigit(s[0])) s = Lead + s;
        if (s.Length > MaxLength) s = s[..MaxLength].TrimEnd('-');
        return s;
    }

    /// <summary>A slug as the format says: lowercase letters, digits and single dashes, a letter first, no dash last, at most <see cref="MaxLength"/>.</summary>
    public static bool IsValid(string? slug) => slug is { Length: > 0 and <= MaxLength } && Format().IsMatch(slug);

    /// <summary>A text field that is a slug field (<see cref="FieldDescriptor.SlugFrom"/>, <see cref="FieldDescriptor.SlugCheck"/> or <see cref="FieldDescriptor.SlugFrozen"/>).</summary>
    public static bool IsSlugField(FieldDescriptor d) => d.Kind == FieldKind.Text && !d.Hidden && (!string.IsNullOrEmpty(d.SlugFrom) || d.SlugCheck is not null || d.SlugFrozen);

    [GeneratedRegex(@"^[a-z][a-z0-9]*(?:-[a-z0-9]+)*\z", RegexOptions.CultureInvariant)]
    private static partial Regex Format();
}

/// <summary>SCRUM-1251: the library texts of a slug field that names none.</summary>
public static class SlugTexts
{
    /// <summary>Under a published (frozen) slug.</summary>
    public static TranslatableText Frozen { get; } = TranslatableText.Of(
        ("en", "Published: the slug is fixed. Renaming changes only the title."),
        ("fa", "منتشر شده است: نامک ثابت است و تغییر نام فقط عنوان را عوض می‌کند."));

    /// <summary>When the slug is taken among its siblings: <c>{0}</c> the taken slug, <c>{1}</c> the free one used instead.</summary>
    public static TranslatableText Taken { get; } = TranslatableText.Of(
        ("en", "\"{0}\" is already used here, so \"{1}\" is used instead."),
        ("fa", "«{0}» پیش‌تر در این بخش به کار رفته است، پس «{1}» به جای آن به کار می‌رود."));
}
