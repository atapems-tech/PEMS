using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// The "list" of a record grid count as composed texts. The lookup may point to a model row too ({tag.name}); the reader needs its read right and the right to
// the field, else it reads as nothing.
public static partial class RecordListTexts
{
    public const int MaxText = 300;

    [GeneratedRegex(@"\{([a-z][a-z0-9-]*)(?:\.([A-Za-z][A-Za-z0-9-]*)(?:\.([A-Za-z][A-Za-z0-9-]*))?)?\}")]
    private static partial Regex Part();

    [GeneratedRegex(@"\[([^\[\]]*)\]")]
    private static partial Regex Group();

    private static string? Value(RecordModel child, Match part, IReadOnlyDictionary<string, RecordModel>? models)
    {
        var name = part.Groups[1].Value;
        if (!part.Groups[2].Success) return RecordFields.Of(child, name) is null ? null : RecordSql.Column(child, name);
        if (child.Field(name) is not { Type: "lookup", Target: { } key } || models?.GetValueOrDefault(key) is not { } model
            || RecordFields.Of(model, part.Groups[2].Value) is null) return null;
        var value = RecordGridProvider.LabelOrderSql(child, name, model, part.Groups[2].Value, null);
        if (!part.Groups[3].Success) return value;
        // a lookup of that model ({post.team.name})
        return LookupTargets.Sql(model.Field(part.Groups[2].Value)?.Target, part.Groups[3].Value, value);
    }

    private static string Shown(RecordModel child, Match part, IReadOnlyDictionary<string, RecordModel>? models)
    {
        var value = Value(child, part, models) ?? "NULL";
        var own = part.Groups[2].Success ? null : RecordFields.Of(child, part.Groups[1].Value);
        var text = own switch
        {
            { Type: "date" or "datetime" } => $"CONVERT(nvarchar(10), {value}, 23)",
            { Type: "text", MaxLength: > 400 } or { Type: "text", MaxLength: null, Multiline: true } => $"CONVERT(nvarchar(max), {value})",
            _ => $"CONVERT(nvarchar(400), {value})",
        };
        return $"COALESCE({text}, N'')";
    }

    /// <summary>The child fields the placeholders start from (none without a text).</summary>
    public static IReadOnlyList<string> Fields(string? text) => text is null ? []
        : Part().Matches(text).Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal).ToList();

    public static void Check(JsonObject count, string at, List<DefinitionFieldError> errors)
    {
        if (Str(count["text"]) is not { Length: > 0 and <= MaxText } text || !Part().IsMatch(text)
            || Group().Replace(Part().Replace(text, ""), "").Any(c => c is '{' or '}' or '[' or ']'))
            errors.WrongType(at + "/text", "text is a text with {field} and {lookup.Property} placeholders of the child row, such as \"{buyer.FirstName} "
                + "({kind.Name})\".");
        if (count["field"] is not null) errors.WrongType(at + "/field", "A list of texts names no field: the text names what is shown.");
        if (count["separator"] is { } separator && Str(separator) is not { Length: >= 1 and <= 5 })
            errors.WrongType(at + "/separator", "separator is a text of 1 to 5 characters (\", \" when left out).");
    }

    /// <summary>The first placeholder of <paramref name="text"/> the child cannot give: neither a field of it nor of the row a lookup of it points to. Null
    /// when all are known.</summary>
    public static string? Unknown(RecordModel child, string text, IReadOnlyDictionary<string, RecordModel>? models = null)
        => Part().Matches(text).FirstOrDefault(m => Value(child, m, models) is null)?.Value;

    /// <summary>The models the placeholders of <paramref name="text"/> point to, with the fields it names of each. Pure.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> Models(RecordModel child, string text)
        => Part().Matches(text).Where(m => m.Groups[2].Success).Select(m => (child.Field(m.Groups[1].Value)?.Target, Field: m.Groups[2].Value))
            .Where(m => RecordSql.IsModel(m.Target))
            .GroupBy(m => m.Target!, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(m => m.Field).Distinct(StringComparer.Ordinal).ToList(), StringComparer.Ordinal);

    /// <summary>The models of <see cref="Models"/> whose named fields the reader may read.</summary>
    public static async Task<Dictionary<string, RecordModel>> ReadableAsync(IServiceProvider services, RecordModel child, string text, bool open,
        IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        var found = new Dictionary<string, RecordModel>(StringComparer.Ordinal);
        foreach (var (key, fields) in Models(child, text))
            if (await services.GetRequiredService<RecordModelRegistry>().GetAsync(key, ct) is { } model && !model.HiddenFrom(roles).Intersect(fields).Any()
                && (open && !model.Fixed || child.Fields.Any(f => ModelLabelWith.Covers(f, model, fields))
                    || await RecordAccess.CanReadAsync(services, model, roles, ct)))
                found[key] = model;
        return found;
    }

    /// <summary>The SQL text of one child row: the fixed parts of the template as parameters, each placeholder as the column or the looked-up property, empty
    /// for nothing; trimmed. Pure.</summary>
    public static string Sql(RecordModel child, string text, Func<object?, string> param, IReadOnlyDictionary<string, RecordModel>? models = null)
    {
        var at = 0;
        var whole = new List<string>();
        foreach (Match group in Group().Matches(text))   // a bracketed part shows only with a value in it
        {
            whole.Add(Joined(child, text[at..group.Index], param, models));
            var values = Part().Matches(group.Groups[1].Value).Select(m => Shown(child, m, models)).ToList();
            whole.Add($"CASE WHEN CONCAT(N'', {string.Join(", ", values.DefaultIfEmpty("N''"))}) = N'' THEN N'' ELSE "
                + $"{Joined(child, group.Groups[1].Value, param, models)} END");
            at = group.Index + group.Length;
        }
        whole.Add(Joined(child, text[at..], param, models));
        return $"LTRIM(RTRIM({(whole.Count == 1 ? whole[0] : $"CONCAT({string.Join(", ", whole)})")}))";
    }

    private static string Joined(RecordModel child, string text, Func<object?, string> param, IReadOnlyDictionary<string, RecordModel>? models)
    {
        var parts = new List<string> { "N''" };
        var at = 0;
        foreach (Match m in Part().Matches(text))
        {
            if (m.Index > at) parts.Add(param(text[at..m.Index]));
            parts.Add(Shown(child, m, models));
            at = m.Index + m.Length;
        }
        if (at < text.Length) parts.Add(param(text[at..]));
        return $"CONCAT({string.Join(", ", parts.Count == 1 ? parts.Append("N''") : parts)})";
    }
}
