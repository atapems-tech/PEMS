using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PEMS.Application.Definitions;

// every name in the system (schema, table, column, address, permission, text key) is built from slugs only, so an engine needs nothing
// but the slugs to find anything. This file is the one rule for a slug: its format, how it is made from the English name, the reserved words, and the free slug
// among siblings. Pure.

/// <summary>The objects that carry a slug, and so the sibling scopes of the uniqueness rule.</summary>
public static class SlugKinds
{
    public const string Module = "module", Model = "model", Screen = "screen", Field = "field", Workflow = "workflow", Status = "status",
        Transition = "transition", Choice = "choice";

    public static readonly IReadOnlyList<string> All = [Module, Model, Screen, Field, Workflow, Status, Transition, Choice];

    /// <summary>The four definition kinds of the redesign (stored in <c>[admin].[module|model|screen|workflow]</c>).</summary>
    public static readonly IReadOnlyList<string> DefinitionKinds = [Module, Model, Screen, Workflow];

    public static bool IsKnown(string? kind) => kind is not null && All.Contains(kind, StringComparer.Ordinal);
}

/// <summary>What is wrong with a slug, or <see cref="None"/>.</summary>
public enum SlugProblem { None, Empty, Format, Reserved, Taken, OnePerModel, NoParent }

/// <summary>The answer of a slug check: the slug, whether it is free, the first free slug, and why not.</summary>
public sealed record SlugCheck(string Slug, bool Available, string? Suggestion, SlugProblem Problem)
{
    /// <summary>The problem as the word the address answers (<c>taken</c>, <c>one-per-model</c> ...); null when available.</summary>
    public string? ProblemCode => Problem switch
    {
        SlugProblem.None => null,
        SlugProblem.OnePerModel => "one-per-model",
        SlugProblem.NoParent => "no-parent",
        _ => Problem.ToString().ToLowerInvariant(),
    };

    /// <summary>The reason in fa and en; empty when available.</summary>
    public (string Fa, string En) Message => Problem switch
    {
        SlugProblem.Empty => ("نام انگلیسی را بنویسید؛ شناسه از آن ساخته می‌شود.", "Type the English name; the slug is made from it."),
        SlugProblem.Format => ("شناسه فقط حرف کوچک انگلیسی، رقم و خط تیره دارد، با حرف شروع می‌شود و حداکثر ۶۰ نویسه است.", "A slug has only "
            + "lowercase letters, digits and dashes, starts with a letter and has at most 60 characters."),
        SlugProblem.Reserved => ("این شناسه رزرو شده است.", "This slug is reserved."),
        SlugProblem.Taken => ("این شناسه را مورد دیگری در همین سطح دارد.", "Another item at the same level has this slug."),
        SlugProblem.OnePerModel => ("این مدل گردش‌کار دارد؛ هر مدل فقط یک گردش‌کار دارد.", "This model already has a workflow; a model has one workflow."),
        SlugProblem.NoParent => ("ماژول، مدل یا فیلدی که این مورد به آن تعلق دارد را مشخص کنید.", "Name the module, model or field this item belongs to."),
        _ => ("", ""),
    };
}

/// <summary>The slug rule (design §3.4d, owner 2026-12-11).</summary>
public static class Slug
{
    public const int MaxLength = 60;

    private static readonly Regex Shape = new("^[a-z](-?[a-z0-9])*$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>The system columns of every table, as slugs; reserved as field slugs. <c>record-key</c>, the stable key of a shipped row (null for other
    /// rows).</summary>
    public static readonly IReadOnlyList<string> SystemColumns = ["id", "record-key", "is-active", "created-at", "created-by", "updated-at", "updated-by",
        "row-version"];

    /// <summary>Module slugs: the system module, SQL schemas of the server, and today's address prefixes.</summary>
    public static readonly IReadOnlyList<string> ReservedModules = ["admin", "dbo", "sys", "guest", "information-schema", "api", "account", "preview", "p", "f",
        "d", "a"];

    /// <summary>Model slugs that are addresses under the model (<c>/m/x/new</c>, <c>/m/x/{id}/edit</c>); the same words for the screens of a model, which live
    /// at <c>/m/x/&lt;screen&gt;</c>.</summary>
    public static readonly IReadOnlyList<string> ReservedModels = ["new", "edit"];

    /// <summary>The slug of the system module.</summary>
    public const string AdminModule = "admin";

    /// <summary>True for a slug of the right format: lowercase letters, digits and single dashes, a letter first, no dash last, at most 60
    /// characters.</summary>
    public static bool IsValid(string? slug) => slug is { Length: > 0 and <= MaxLength } && Shape.IsMatch(slug);

    /// <summary>
    /// The slug made from an English name: A-Z lowercased (ASCII only, the same rule as <c>PemsSlug.make</c> in pems-slug.js; both run
    /// <c>tools/js-tests/slug-cases.json</c>), every run of other characters becomes one dash, the dashes at the ends go, a letter is put first when it starts
    /// with a digit, and it is cut to 60 characters (no dash left at the end). A name with no Latin letter or digit gives the empty text.
    /// </summary>
    public static string FromName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        var sb = new StringBuilder(name.Length);
        var dash = false;
        foreach (var raw in name)
        {
            var c = raw is >= 'A' and <= 'Z' ? (char)(raw + ('a' - 'A')) : raw;
            if (c is >= 'a' and <= 'z' or >= '0' and <= '9') { if (dash && sb.Length > 0) sb.Append('-'); dash = false; sb.Append(c); }
            else dash = true;
        }
        if (sb.Length == 0) return "";
        if (sb[0] is >= '0' and <= '9') sb.Insert(0, 'x');
        return Cut(sb.ToString(), MaxLength);
    }

    /// <summary>The text cut to <paramref name="max"/> characters with no dash at the end.</summary>
    private static string Cut(string slug, int max) => (slug.Length <= max ? slug : slug[..max]).TrimEnd('-');

    /// <summary>The reserved slugs of a kind (empty for a kind with none).</summary>
    public static IReadOnlyList<string> Reserved(string kind) => kind switch
    {
        SlugKinds.Module => ReservedModules,
        SlugKinds.Model => ReservedModels,
        SlugKinds.Screen => ReservedModels,
        SlugKinds.Field => SystemColumns,
        _ => [],
    };

    public static bool IsReserved(string kind, string slug) => Reserved(kind).Contains(slug, StringComparer.Ordinal);

    /// <summary>The slug in PascalCase, the name a permission set gives its module: <c>tool-loans</c> is <c>ToolLoans</c>, <c>part-2</c> is
    /// <c>Part2</c>.</summary>
    public static string PascalName(string slug) => string.Concat(slug.Split('-').Select(word => char.ToUpperInvariant(word[0]) + word[1..]));

    /// <summary>The first free slug: the slug itself, else <c>slug-2</c>, <c>slug-3</c> ..., the base cut so the whole stays within 60 characters. Null for a
    /// slug that is not valid.</summary>
    public static string? Free(string kind, string slug, IReadOnlyCollection<string> taken)
    {
        if (!IsValid(slug)) return null;
        bool Busy(string s) => taken.Contains(s, StringComparer.Ordinal) || IsReserved(kind, s);
        if (!Busy(slug)) return slug;
        for (var n = 2; n < 10_000; n++)
        {
            var suffix = "-" + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var candidate = Cut(slug, MaxLength - suffix.Length) + suffix;
            if (!Busy(candidate)) return candidate;
        }
        return null;
    }

    /// <summary>
    /// Checks a slug against the format, the reserved words of its kind and the slugs of its siblings (<paramref name="taken"/>, without the item itself).
    /// <paramref name="workflowExists"/>: for a workflow, the model already has one (one workflow per model).
    /// </summary>
    public static SlugCheck Check(string kind, string? slug, IReadOnlyCollection<string> taken, bool workflowExists = false)
    {
        slug = (slug ?? "").Trim();
        if (slug.Length == 0) return new SlugCheck("", false, null, SlugProblem.Empty);
        if (!IsValid(slug))
        {
            var fixedUp = FromName(slug);
            return new SlugCheck(slug, false, fixedUp.Length == 0 ? null : Free(kind, fixedUp, taken), SlugProblem.Format);
        }
        if (kind == SlugKinds.Workflow && workflowExists) return new SlugCheck(slug, false, null, SlugProblem.OnePerModel);
        if (IsReserved(kind, slug)) return new SlugCheck(slug, false, Free(kind, slug, taken), SlugProblem.Reserved);
        if (taken.Contains(slug, StringComparer.Ordinal)) return new SlugCheck(slug, false, Free(kind, slug, taken), SlugProblem.Taken);
        return new SlugCheck(slug, true, slug, SlugProblem.None);
    }

    /// <summary>The address of a definition: its parent's address, then <c>.slug</c> (<c>m</c>, <c>m.x</c>, <c>m.x.s</c>); the key of the four kinds in the
    /// definition store.</summary>
    public static string Address(params string?[] slugs) => string.Join('.', slugs.Where(s => !string.IsNullOrEmpty(s)));

    /// <summary>The key of a definition of the four kinds from its slugs: a module <c>m</c>, a model <c>m.x</c>, a screen <c>m.x.s</c> or <c>m.s</c> (module
    /// screen), a workflow <c>m.x</c> (one per model).</summary>
    public static string? KeyOf(string kind, string module, string? model, string? slug) => kind switch
    {
        SlugKinds.Module => module,
        SlugKinds.Model => Address(module, slug),
        SlugKinds.Screen => Address(module, model, slug),
        SlugKinds.Workflow => string.IsNullOrEmpty(model) ? null : Address(module, model),
        _ => null,
    };

    /// <summary>
    /// The slugs of a key of the four kinds (the reverse of <see cref="KeyOf"/>): module, model (null for a module or a module screen) and the item's own slug.
    /// False for a key that is not made of valid slugs (an old key such as a workflow <c>erm-approval</c> has no module and model).
    /// </summary>
    public static bool TryParseKey(string kind, string? key, out string module, out string? model, out string slug)
    {
        module = ""; model = null; slug = "";
        if (string.IsNullOrEmpty(key)) return false;
        var parts = key.Split('.');
        if (!parts.All(IsValid)) return false;
        switch (kind, parts.Length)
        {
            case (SlugKinds.Module, 1): module = slug = parts[0]; return true;
            case (SlugKinds.Model, 2): module = parts[0]; slug = parts[1]; return true;
            case (SlugKinds.Screen, 2): module = parts[0]; slug = parts[1]; return true;
            case (SlugKinds.Screen, 3): module = parts[0]; model = parts[1]; slug = parts[2]; return true;
            case (SlugKinds.Workflow, 2): module = parts[0]; model = slug = parts[1]; return true;
            default: return false;
        }
    }

    /// <summary>The slugs of the objects of a list in a payload (<c>fields</c>, <c>statuses</c>, <c>transitions</c>, <c>choices</c>): the <c>slug</c> of each
    /// item.</summary>
    public static IReadOnlyList<string> SlugsIn(JsonNode? list)
        => (list as JsonArray ?? []).OfType<JsonObject>().Select(o => o["slug"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null).OfType<string>()
            .ToList();
}
