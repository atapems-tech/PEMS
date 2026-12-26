using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (ERP round 1): the "list" of a record grid count as composed texts. A count of measure list with "text" shows one text per child row, joined into one column of the parent:
//   "counts": [ { "name": "people", "recordType": "shop.order-line", "parent": "order", "measure": "list", "text": "{buyer.FirstName} {buyer.LastName} ({kind.Name})",
//                 "separator": ", ", "order": "line-no", "where": { "is-active": true } } ]
// A placeholder is a field of the child ({quantity}) or a property of the entity row one of its lookups points to ({buyer.FirstName}); an empty value reads as nothing and the text of a
// row is trimmed. SCRUM-1082: the lookup may point to a model row too ({tag.name}); the reader needs its read right and the right to the field, else it reads as nothing. SCRUM-1070: a third name follows a key property of that entity to the row it points to ({post.TeamId.Name}), and a part in square brackets is left out when none of
// its placeholders has a value ("{post.Title}[ ({post.TeamId.Name})]"). The texts come in the order of "order" (when given), then of the child rows. It is read in the one grouped read of the count, under the child's read right, row access
// (SCRUM-1111: the second name may also be a reference of that entity by its name, {buyer.Department.Name})
// and where, as every count. SCRUM-1364: a date or a date-time of the child is shown as yyyy-MM-dd, a long text field of the child whole, and a reader without the read right of a field
// the text names gets no texts, as with "field". Without "text" a list is the comma list of the values of "field", as before.
public static partial class RecordListTexts
{
    public const int MaxText = 300;

    [GeneratedRegex(@"\{([a-z][a-z0-9-]*)(?:\.([A-Za-z][A-Za-z0-9-]*)(?:\.([A-Za-z][A-Za-z0-9]*))?)?\}")]
    private static partial Regex Part();

    [GeneratedRegex(@"\[([^\[\]]*)\]")]
    private static partial Regex Group();

    /// <summary>The SQL value of a placeholder over the child row: its own column, a property of the entity row its lookup points to, or a property of the row a key property of that one points to.</summary>
    private static string? Value(RecordType child, Match part, IReadOnlyDictionary<string, RecordType>? models)
    {
        var name = part.Groups[1].Value;
        if (!part.Groups[2].Success) return RecordFields.Of(child, name) is null ? null : RecordSql.Column(child, name);
        if (child.Field(name) is { Type: "lookup", Target: { } key } && models?.GetValueOrDefault(key) is { } model)   // SCRUM-1082
        {
            if (RecordFields.Of(model, part.Groups[2].Value) is null) return null;
            var value = RecordGridProvider.LabelOrderSql(child, name, model, part.Groups[2].Value, null);
            if (!part.Groups[3].Success) return value;
            return RecordEntityLookups.EntityName(model.Field(part.Groups[2].Value)?.Target) is { } pointed ? Of(RecordWhere.EntityKeyTable(pointed), part, value) : null;   // SCRUM-1420: a lookup of that model ({post.team.Name})
        }
        var first = RecordGridProvider.EntityLabelOrderSql(child, name, part.Groups[2].Value);
        if (!part.Groups[3].Success) return first;
        if (first is null) return RelatedSql(child, name, part.Groups[2].Value, part.Groups[3].Value);   // a reference of the entity by its name ({buyer.Department.Name})
        return RecordEntityLookups.EntityName(child.Field(name)?.Target) is { } entity ? Of(RecordWhere.PointedTable(entity, part.Groups[2].Value), part, first) : null;
    }

    /// <summary>The third name of a placeholder: a property of the row of <paramref name="table"/> with the key <paramref name="id"/>.</summary>
    private static string? Of((string Table, string Key, IReadOnlyDictionary<string, string> Columns)? table, Match part, string id)
        => table is { } next && next.Columns.TryGetValue(part.Groups[3].Value, out var column) ? $"(SELECT TOP (1) n_s.{column} FROM {next.Table} n_s WHERE n_s.{next.Key} = {id})" : null;

    /// <summary>SCRUM-1364: the placeholder as a text, empty for nothing. A date of the child as yyyy-MM-dd; its long texts (no length, or one above 400) whole, everything else in 400 characters.</summary>
    private static string Shown(RecordType child, Match part, IReadOnlyDictionary<string, RecordType>? models)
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

    /// <summary>SCRUM-1364: the child fields the placeholders start from (none without a text).</summary>
    public static IReadOnlyList<string> Fields(string? text) => text is null ? [] : Part().Matches(text).Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal).ToList();

    public static void Check(JsonObject count, string at, List<DefinitionFieldError> errors)
    {
        if (EntityJson.Str(count["text"]) is not { Length: > 0 and <= MaxText } text || !Part().IsMatch(text) || Group().Replace(Part().Replace(text, ""), "").Any(c => c is '{' or '}' or '[' or ']'))
            errors.Add(new(at + "/text", "wrong-type", "Def_Err_Type", "text is a text with {field} and {lookup.Property} placeholders of the child row, such as \"{buyer.FirstName} ({kind.Name})\"."));
        if (count["field"] is not null) errors.Add(new(at + "/field", "wrong-type", "Def_Err_Type", "A list of texts names no field: the text names what is shown."));
        if (count["separator"] is { } separator && EntityJson.Str(separator) is not { Length: >= 1 and <= 5 })
            errors.Add(new(at + "/separator", "wrong-type", "Def_Err_Type", "separator is a text of 1 to 5 characters (\", \" when left out)."));
    }

    /// <summary>The first placeholder of <paramref name="text"/> the child cannot give: neither a field of it nor a property of the entity a lookup of it points to. Null when all are known.</summary>
    public static string? Unknown(RecordType child, string text, IReadOnlyDictionary<string, RecordType>? models = null)
        => Part().Matches(text).FirstOrDefault(m => Value(child, m, models) is null)?.Value;

    /// <summary>SCRUM-1082: the models the placeholders of <paramref name="text"/> point to, with the fields it names of each. Pure.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> Models(RecordType child, string text)
        => Part().Matches(text).Where(m => m.Groups[2].Success).Select(m => (child.Field(m.Groups[1].Value)?.Target, Field: m.Groups[2].Value)).Where(m => RecordSql.IsModelKey(m.Target, out _, out _))
            .GroupBy(m => m.Target!, StringComparer.Ordinal).ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(m => m.Field).Distinct(StringComparer.Ordinal).ToList(), StringComparer.Ordinal);

    /// <summary>SCRUM-1082: the models of <see cref="Models"/> whose named fields the reader may read.</summary>
    public static async Task<Dictionary<string, RecordType>> ReadableAsync(IServiceProvider services, RecordType child, string text, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        var found = new Dictionary<string, RecordType>(StringComparer.Ordinal);
        foreach (var (key, fields) in Models(child, text))
            if (await services.GetRequiredService<RecordTypeRegistry>().GetAsync(key, ct) is { } model && await RecordAccess.CanReadAsync(services, model, roles, ct) && !model.HiddenFrom(roles).Intersect(fields).Any())
                found[key] = model;
        return found;
    }

    /// <summary>SCRUM-1111: a property of the row a reference of the looked-up entity points to; null when a part is unknown.</summary>
    private static string? RelatedSql(RecordType child, string lookup, string navigation, string property)
    {
        if (child.Field(lookup) is not { Type: "lookup", Target: { } target } || RecordEntityLookups.EntityName(target) is not { } entityName || RecordWhere.EntityKeyTable(entityName) is not { } entity
            || RecordWhere.EntityReference(entityName, navigation) is not { } reference || RecordWhere.EntityKeyTable(reference.Entity) is not { } related || !related.Columns.TryGetValue(property, out var column)) return null;
        var own = RecordSql.Column(child, lookup);
        return $"(SELECT TOP (1) r_s.{column} FROM {entity.Table} e_s INNER JOIN {related.Table} r_s ON r_s.{related.Key} = e_s.{reference.Column} WHERE e_s.{entity.Key} = {(own.StartsWith('[') ? RecordSql.Quoted(child.Key) + "." : "")}{own})";
    }

    /// <summary>The SQL text of one child row: the fixed parts of the template as parameters, each placeholder as the column or the looked-up property, empty for nothing; trimmed. Pure.</summary>
    public static string Sql(RecordType child, string text, Func<object?, string> param, IReadOnlyDictionary<string, RecordType>? models = null)
    {
        var at = 0;
        var whole = new List<string>();
        foreach (Match group in Group().Matches(text))   // a bracketed part shows only with a value in it
        {
            whole.Add(Joined(child, text[at..group.Index], param, models));
            var values = Part().Matches(group.Groups[1].Value).Select(m => Shown(child, m, models)).ToList();
            whole.Add($"CASE WHEN CONCAT(N'', {string.Join(", ", values.DefaultIfEmpty("N''"))}) = N'' THEN N'' ELSE {Joined(child, group.Groups[1].Value, param, models)} END");
            at = group.Index + group.Length;
        }
        whole.Add(Joined(child, text[at..], param, models));
        return $"LTRIM(RTRIM({(whole.Count == 1 ? whole[0] : $"CONCAT({string.Join(", ", whole)})")}))";
    }

    private static string Joined(RecordType child, string text, Func<object?, string> param, IReadOnlyDictionary<string, RecordType>? models)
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
