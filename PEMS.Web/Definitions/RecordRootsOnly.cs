using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1082: <c>"rootsOnly": { "parent": "parent-letter", "param": "view", "equals": "thread" }</c> on a record grid: while the request asks for it, a row whose parent is in the list too is left
/// out, so a conversation shows one line. "In the list" is what the fixed where and the row access keep: a row whose parent the reader cannot see stays.
/// </summary>
public static class RecordRootsOnly
{
    public const string Parameter = "rootsOnly";

    public static void Validate(JsonNode? node, IReadOnlyCollection<string> fields, List<DefinitionFieldError> errors)
    {
        if (node is null) return;
        if (node is not JsonObject roots) { errors.WrongType("/rootsOnly", "rootsOnly is an object: parent, param, equals."); return; }
        errors.ExpectKnown(roots, CatalogInputs.Of("source:record.rootsOnly"), "/rootsOnly", "a property of rootsOnly");
        if (EntityJson.Str(roots["parent"]) is not { } parent || !fields.Contains(parent))
            errors.NotExposed("/rootsOnly/parent", "parent is one of the fields: the one that holds the id of the row above.");
        if (EntityJson.Str(roots["param"]) is not { } param || !RecordLookups.Label.IsMatch(param))
            errors.Required("/rootsOnly/param", "param names the request parameter that asks for the first rows only.");
        if (roots["equals"] is { } equals && EntityJson.Str(equals) is not { Length: > 0 })
            errors.WrongType("/rootsOnly/equals", "equals is the text the parameter must have (true when left out).");
    }

    /// <summary>Adds the condition when the request asks for it; <paramref name="filter"/> holds the row access and the fixed where already.</summary>
    public static void Apply(RecordFilter filter, RecordType type, JsonObject? roots, Func<string, string?> parameter)
    {
        if (roots is null || EntityJson.Str(roots["param"]) is not { } param) return;
        if (!string.Equals(parameter(param)?.Trim(), EntityJson.Str(roots["equals"]) ?? "true", StringComparison.OrdinalIgnoreCase)) return;
        if (EntityJson.Str(roots["parent"]) is not { } parent || RecordFields.Of(type, parent) is null) { filter.Add("1 = 0"); return; }
        var column = RecordSql.Column(type, parent);
        filter.Add($"({column} IS NULL OR {column} NOT IN (SELECT {RecordSql.Sys(type, "id")} FROM {RecordSql.Quoted(type.Key)}{filter.Sql}))");
    }
}
