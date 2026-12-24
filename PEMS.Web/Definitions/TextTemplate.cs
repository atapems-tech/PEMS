using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;
using static PEMS.Web.Definitions.EntityChecks;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1146: an entity grid's <c>template</c>: <c>{ "fields": ["Subject", "Body"], "html": ["Body"], "values": { "UserName": { "en": "Sample User", "fa": "کاربر نمونه" }, "Date": "$today",
/// "LetterType": { "field": "LetterType", "default": "Outgoing" } } }</c>. Each <c>{{name}}</c> token (letters only, any case) of the listed text fields is replaced by its value: a text, a fa/en
/// text in the request's language, <c>"$today"</c> (yyyy-MM-dd) or another field of the row (with a default when it is empty). A field in <c>html</c> gets the values HTML-encoded. A token
/// without a value stays as it is. The fields are fields of the data source; nothing else is read.
/// </summary>
public static class TextTemplate
{
    private static readonly System.Text.RegularExpressions.Regex Token = new(@"\{\{\s*([A-Za-z]+)\s*\}\}", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    public const string Today = "$today";

    public static void Validate(JsonNode node, EntityRegistration entity, IReadOnlyCollection<string> fields, List<DefinitionFieldError> errors)
    {
        if (node is not JsonObject t || t["fields"] is not JsonArray { Count: > 0 } names || t["values"] is not JsonObject values || t["html"] is not (null or JsonArray))
        {
            errors.Add(Wrong("/template", "template is { fields: [text fields], values: { name: value }, html: [fields] }."));
            return;
        }
        var listed = names.Select(EntityJson.Str).ToList();
        foreach (var f in listed)
            if (f is null || !fields.Contains(f) || entity.ClrType.GetProperty(f)?.PropertyType != typeof(string))
                errors.Add(NotExposed("/template/fields", $"'{f}' is not a text field of this data source."));
        foreach (var f in (t["html"] as JsonArray ?? []).Select(EntityJson.Str))
            if (f is null || !listed.Contains(f)) errors.Add(NotExposed("/template/html", $"'{f}' is not one of the template fields."));
        foreach (var (name, value) in values)
        {
            var at = $"/template/values/{name}";
            if (!Token.IsMatch("{{" + name + "}}")) errors.Add(Wrong(at, "A token name is letters only."));
            else if (value is JsonObject o && o.ContainsKey("field"))
            {
                if (EntityJson.Str(o["field"]) is not { } field || !fields.Contains(field)) errors.Add(NotExposed($"{at}/field", "The field is a field of this data source."));
                if (o["default"] is { } d && EntityJson.Str(d) is null) DataSourceDefinitionKind.CheckLabel(d, $"{at}/default", errors);
            }
            else if (value is JsonObject) DataSourceDefinitionKind.CheckLabel(value, at, errors);
            else if (EntityJson.Str(value) is null) errors.Add(Wrong(at, "A value is a text, a fa/en text, \"$today\" or { field, default }."));
        }
    }

    /// <summary>Fills the template fields of one row (its keys are the camel-case field names).</summary>
    public static void Fill(JsonObject template, IDictionary<string, object?> row, string? culture)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, node) in template["values"] as JsonObject ?? new JsonObject())
            if (Value(node, row, culture) is { } value) values[name] = value;
        var html = (template["html"] as JsonArray ?? []).Select(EntityJson.Str).OfType<string>().ToHashSet(StringComparer.Ordinal);
        foreach (var field in (template["fields"] as JsonArray ?? []).Select(EntityJson.Str).OfType<string>())
        {
            var key = EntityCatalog.Camel(field);
            if (row.TryGetValue(key, out var text) && text is string s) row[key] = Apply(s, values, html.Contains(field));
        }
    }

    /// <summary>The text with each known token replaced (HTML-encoded when <paramref name="htmlEncode"/>); an unknown token stays as it is.</summary>
    public static string Apply(string text, IReadOnlyDictionary<string, string> values, bool htmlEncode)
        => Token.Replace(text, m => values.TryGetValue(m.Groups[1].Value, out var v) ? (htmlEncode ? System.Net.WebUtility.HtmlEncode(v) : v) : m.Value);

    private static string? Value(JsonNode? node, IDictionary<string, object?> row, string? culture)
    {
        if (EntityJson.Str(node) is { } text) return text == Today ? DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : text;
        if (node is JsonObject o && o.ContainsKey("field"))
        {
            var shown = row.TryGetValue(EntityCatalog.Camel(EntityJson.Str(o["field"]) ?? ""), out var raw) ? EntityJson.Show(raw) : "";
            return shown.Length > 0 ? shown : Value(o["default"], row, culture);
        }
        return node is JsonObject label ? label.Deserialize<TranslatableText>(PemsJson.Options)?.Resolve(CultureInfo.InvariantCulture, culture) : null;
    }
}
