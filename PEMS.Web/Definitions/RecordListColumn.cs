using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1364: a count of measure <c>list</c> that is a text to read, not a list of ids: the whole texts of the child rows of each row, one after the other.
/// <c>{ "name": "answers", "recordType": "shop.answer", "parent": "question", "measure": "list", "template": "{answered-at} {answered-by}: {text}", "order": "answered-at", "separator": "\n" }</c>.
/// <c>template</c> takes the place of <c>field</c>: fields of the child in braces with the text between them; a date or a date-time is shown as yyyy-MM-dd, an empty field as nothing.
/// <c>order</c> is the child's field the rows are sorted by (then their id), <c>separator</c> the text between two rows (a comma when left out). A list with none of the three keeps its old form:
/// short values, in their own order, with commas.
/// </summary>
public static class RecordListColumn
{
    public const string Template = "template", Separator = "separator";
    private const int MaxSeparator = 20;

    /// <summary>Whether the list is a text to read (it names a template, an order or a separator).</summary>
    public static bool IsText(JsonObject count) => count[Template] is not null || count["order"] is not null || count[Separator] is not null;

    /// <summary>The child fields the template reads (none without a template).</summary>
    public static IReadOnlyList<string> Names(JsonObject count) => EntityJson.Str(count[Template]) is { } template ? RecordLookups.Names(template) : [];

    public static void Check(JsonObject count, string? measure, string at, List<DefinitionFieldError> errors)
    {
        if (count[Template] is { } template && (measure != "list" || !EntityLabel.IsTemplate(EntityJson.Str(template)) || !RecordLookups.IsLabel(EntityJson.Str(template)) || Names(count).Any(RecordLookups.IsPath)))
            errors.Add(new(at + "/" + Template, "wrong-type", "Def_Err_Type", "template is a text with {field} placeholders of the child, on a list without field."));
        if (count[Separator] is { } separator && (measure != "list" || EntityJson.Str(separator) is not { Length: > 0 and <= MaxSeparator }))
            errors.Add(new(at + "/" + Separator, "wrong-type", "Def_Err_Type", $"separator is the text between two rows of a list (1 to {MaxSeparator} characters)."));
    }

    /// <summary>The read of the list: a row per parent (<c>k</c>) with the joined text (<c>v</c>). The fixed texts of the definition go into the parameters.</summary>
    public static string Sql(RecordType child, JsonObject count, string parent, RecordFilter filter)
    {
        const string text = "CONVERT(nvarchar(max), ";
        string Shown(string name) => RecordFields.Of(child, name) is { Type: "date" or "datetime" } ? $"CONVERT(nvarchar(10), {RecordSql.Column(child, name)}, 23)" : $"{text}{RecordSql.Column(child, name)})";
        string value;
        if (EntityJson.Str(count[Template]) is { } template)
        {
            var parts = new List<string> { text + "N'')" };   // makes the whole text long, and gives CONCAT its two arguments
            var rest = template;
            while (rest.IndexOf('{') is var open and >= 0 && rest.IndexOf('}', open) is var close and > 0)
            {
                if (open > 0) parts.Add(filter.Param(rest[..open]));
                parts.Add(Shown(rest[(open + 1)..close]));
                rest = rest[(close + 1)..];
            }
            if (rest.Length > 0) parts.Add(filter.Param(rest));
            value = $"CONCAT({string.Join(", ", parts)})";   // CONCAT shows nothing for an empty field
        }
        else value = Shown(EntityJson.Str(count["field"])!);
        var order = EntityJson.Str(count["order"]) is { } by ? RecordSql.Column(child, by) + ", " : "";
        var separator = filter.Param(EntityJson.Str(count[Separator]) ?? ",");
        return $"SELECT {parent} AS [k], STRING_AGG({value}, {separator}) WITHIN GROUP (ORDER BY {order}{RecordSql.Sys(child, "id")}) AS [v] FROM {RecordSql.Quoted(child.Key)}{filter.Sql} GROUP BY {parent};";
    }
}
