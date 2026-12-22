using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (wave 2f): the model section "index": a record is kept in the knowledge base (the semantic search) when it is written.
//   "index": { "target": "knowledge-base", "type": "Letter", "text": ["letter-number", "subject", "body"], "plain": ["body"] }
// After the record is written (a create, an update, in any pipeline: a form action, a flow effect, an import) the texts of the listed fields, in that order and joined by one space, are given to
// the knowledge base as the entry (type, id) of the record; a text that is empty or only white space is left out and a record with no text keeps its old entry. "plain" names the fields whose HTML
// is reduced to its text first (a rich-text body): every tag becomes one space. Best effort, as the search is not the record: a knowledge base that is not set up, an embedding service that is
// down or any failure of the entry never refuses or undoes the write of the record.

/// <summary>The index input of a model: the entry type, the fields whose texts make the entry and which of them hold HTML.</summary>
public sealed record RecordIndexSpec(string Type, IReadOnlyList<string> Text, IReadOnlySet<string> Plain);

public static class RecordIndex
{
    public const string KnowledgeBase = "knowledge-base";
    public const int MaxText = 10, MaxType = 50;
    private static readonly Regex Tag = new("<.*?>", RegexOptions.Compiled);

    /// <summary>The index input of a payload, null when there is none or it is not valid (<see cref="Validate"/> reports why).</summary>
    public static RecordIndexSpec? Parse(JsonNode? node)
    {
        if (node is not JsonObject o || EntityJson.Str(o["target"]) != KnowledgeBase || EntityJson.Str(o["type"]) is not { Length: > 0 } type) return null;
        var text = EntityJson.Names(o["text"]);
        return text.Count == 0 ? null : new RecordIndexSpec(type, text, EntityJson.Names(o["plain"]).ToHashSet(StringComparer.Ordinal));
    }

    public static void Validate(JsonNode? node, RecordType type, List<DefinitionFieldError> errors)
    {
        if (node is null) return;
        if (node is not JsonObject o) { errors.Add(new("/index", "wrong-type", "Def_Err_Type", "index is { target, type, text, plain }.")); return; }
        foreach (var p in o.Select(x => x.Key).Where(k => k is not ("target" or "type" or "text" or "plain")))
            errors.Add(new($"/index/{p}", "unknown-property", "Def_Err_UnknownProperty", $"'{p}' is not a property of index."));
        if (EntityJson.Str(o["target"]) != KnowledgeBase) errors.Add(new("/index/target", "invalid", "Def_Err_Type", $"target is '{KnowledgeBase}' (the only place a record is indexed in today)."));
        if (EntityJson.Str(o["type"]) is not { Length: > 0 and <= MaxType }) errors.Add(new("/index/type", "required", "Def_Err_Required", $"type is the name of the entry type (1 to {MaxType} characters)."));
        var text = EntityJson.Names(o["text"]);
        if (o["text"] is not JsonArray || text.Count is 0 or > MaxText || text.Distinct(StringComparer.Ordinal).Count() != text.Count)
            errors.Add(new("/index/text", "required", "Def_Err_Required", $"text is the list of 1 to {MaxText} different text fields."));
        foreach (var name in text.Where(n => type.Field(n) is not { Type: "text" }))
            errors.Add(new("/index/text", "unknown-field", "Def_Err_UnknownField", $"'{name}' is not a text field of the model."));
        var plain = EntityJson.Names(o["plain"]);
        if (o["plain"] is { } && o["plain"] is not JsonArray) errors.Add(new("/index/plain", "wrong-type", "Def_Err_Type", "plain is a list of fields of text."));
        foreach (var name in plain.Where(n => !text.Contains(n))) errors.Add(new("/index/plain", "unknown-field", "Def_Err_UnknownField", $"'{name}' of plain is not one of text."));
    }

    /// <summary>The entry text of <paramref name="row"/>: the values of the listed fields, tags of the plain ones reduced to spaces, joined by one space; empty ones left out.</summary>
    public static string Content(RecordIndexSpec spec, IReadOnlyDictionary<string, object?> row)
        => string.Join(" ", spec.Text.Select(n =>
        {
            var value = EntityJson.Show(RecordValues.Shown(row.GetValueOrDefault(n)));
            return spec.Plain.Contains(n) && !string.IsNullOrWhiteSpace(value) ? Tag.Replace(value, " ") : value;
        }).Where(s => !string.IsNullOrWhiteSpace(s)));

    /// <summary>Keeps the record in the knowledge base (best effort, see above). Nothing happens for a type without the input, a record without an id or a text, or a host without a knowledge base.</summary>
    public static async Task ApplyAsync(IServiceProvider services, RecordType type, IReadOnlyDictionary<string, object?> row)
    {
        if (type.Index is not { } spec || RecordLookups.Id(row.GetValueOrDefault("id")) is not { } id) return;
        try
        {
            var content = Content(spec, row);
            if (content.Length > 0 && services.GetService<IKnowledgeBaseService>() is { } knowledge) await knowledge.IndexAsync(spec.Type, id, content);
        }
        catch
        {
            // the entry is a convenience for the search: a failure never stops the write of the record
        }
    }
}
