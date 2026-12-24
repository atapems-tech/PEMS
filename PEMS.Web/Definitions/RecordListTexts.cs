using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (ERP round 1): the "list" of a record grid count as composed texts. A count of measure list with "text" shows one text per child row, joined into one column of the parent:
//   "counts": [ { "name": "people", "recordType": "shop.order-line", "parent": "order", "measure": "list", "text": "{buyer.FirstName} {buyer.LastName} ({kind.Name})",
//                 "separator": ", ", "order": "line-no", "where": { "is-active": true } } ]
// A placeholder is a field of the child ({quantity}) or a property of the entity row one of its lookups points to ({buyer.FirstName}); SCRUM-1111 (ERP finish B3): or a property of the row that
// row refers to ({buyer.Department.Name}); an empty value reads as nothing and the text of a
// row is trimmed. The texts come in the order of "order" (when given), then of the child rows. It is read in the one grouped read of the count, under the child's read right, row access
// and where, as every count. Without "text" a list is the comma list of the values of "field", as before.
public static partial class RecordListTexts
{
    public const int MaxText = 300;

    [GeneratedRegex(@"\{([a-z][a-z0-9-]*)(?:\.([A-Za-z][A-Za-z0-9]*)(?:\.([A-Za-z][A-Za-z0-9]*))?)?\}")]
    private static partial Regex Part();

    public static void Check(JsonObject count, string at, List<DefinitionFieldError> errors)
    {
        if (EntityJson.Str(count["text"]) is not { Length: > 0 and <= MaxText } text || !Part().IsMatch(text) || Part().Replace(text, "").Any(c => c is '{' or '}'))
            errors.Add(new(at + "/text", "wrong-type", "Def_Err_Type", "text is a text with {field} and {lookup.Property} placeholders of the child row, such as \"{buyer.FirstName} ({kind.Name})\"."));
        if (count["field"] is not null) errors.Add(new(at + "/field", "wrong-type", "Def_Err_Type", "A list of texts names no field: the text names what is shown."));
        if (count["separator"] is { } separator && EntityJson.Str(separator) is not { Length: >= 1 and <= 5 })
            errors.Add(new(at + "/separator", "wrong-type", "Def_Err_Type", "separator is a text of 1 to 5 characters (\", \" when left out)."));
    }

    /// <summary>The first placeholder of <paramref name="text"/> the child cannot give: neither a field of it nor a property of the entity a lookup of it points to. Null when all are known.</summary>
    public static string? Unknown(RecordType child, string text)
        => Part().Matches(text).FirstOrDefault(m => m.Groups[2].Success ? LookedUp(child, m) is null : RecordFields.Of(child, m.Groups[1].Value) is null)?.Value;

    /// <summary>The SQL value of a placeholder of two or three parts: a property of the entity row a lookup points to, or of the row that one refers to; null when a part is unknown.</summary>
    private static string? LookedUp(RecordType child, Match m)
        => m.Groups[3].Success ? RelatedSql(child, m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value) : RecordGridProvider.EntityLabelOrderSql(child, m.Groups[1].Value, m.Groups[2].Value);

    private static string? RelatedSql(RecordType child, string lookup, string navigation, string property)
    {
        if (child.Field(lookup) is not { Type: "lookup", Target: { } target } || RecordEntityLookups.EntityName(target) is not { } entityName || RecordWhere.EntityKeyTable(entityName) is not { } entity
            || RecordWhere.EntityReference(entityName, navigation) is not { } reference || RecordWhere.EntityKeyTable(reference.Entity) is not { } related || !related.Columns.TryGetValue(property, out var column)) return null;
        var own = RecordSql.Column(child, lookup);
        return $"(SELECT TOP (1) r_s.{column} FROM {entity.Table} e_s INNER JOIN {related.Table} r_s ON r_s.{related.Key} = e_s.{reference.Column} WHERE e_s.{entity.Key} = {(own.StartsWith('[') ? RecordSql.Quoted(child.Key) + "." : "")}{own})";
    }

    /// <summary>The SQL text of one child row: the fixed parts of the template as parameters, each placeholder as the column or the looked-up property, empty for nothing; trimmed. Pure.</summary>
    public static string Sql(RecordType child, string text, Func<object?, string> param)
    {
        var parts = new List<string> { "N''" };
        var at = 0;
        foreach (Match m in Part().Matches(text))
        {
            if (m.Index > at) parts.Add(param(text[at..m.Index]));
            var value = m.Groups[2].Success ? LookedUp(child, m) : RecordSql.Column(child, m.Groups[1].Value);
            parts.Add($"COALESCE(CONVERT(nvarchar(400), {value ?? "NULL"}), N'')");
            at = m.Index + m.Length;
        }
        if (at < text.Length) parts.Add(param(text[at..]));
        return $"LTRIM(RTRIM(CONCAT({string.Join(", ", parts)})))";
    }
}
