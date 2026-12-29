using System.Text.Json.Nodes;
using PEMS.Application.Grids;

namespace PEMS.Web.Definitions;

public static class RecordLookupTree
{
    /// <summary>Whether the lookup asks for a path and names the model of the tree.</summary>
    public static bool Names(JsonObject lookup) => RecordLookupPaths.IsPath(lookup[RecordLookupPaths.Property]) && IsModelName(lookup["target"]);

    /// <summary>The model and the lookup as <see cref="RecordLookupPaths"/> reads them: the field points to the model the lookup names.</summary>
    public static (RecordModel Type, JsonObject Lookup) Over(RecordModel type, JsonObject lookup)
    {
        if (Str(lookup["target"]) is not { } target) return (type, lookup);
        var chained = lookup["from"] is not null;
        if (RecordLookups.SourceOf(type, lookup) is not { Type: "lookup" } source || !chained && !SameRows(source.Target, target))
            throw new GridQueryException($"The lookup '{Str(lookup["name"])}' is not set up.");
        var over = (JsonObject)lookup.DeepClone();
        over.Remove("from");
        over["field"] = source.Name;
        return (type with { Fields = [.. type.Fields.Where(f => f.Name != source.Name), source with { Target = target }] }, over);
    }

    private static bool SameRows(string? own, string target)
        => own == target || ModelAdoptions.TableOf(own) is { } table && ModelAdoptions.TableOf(target) is { } adopted
            && string.Equals(table.Table, adopted.Table, StringComparison.OrdinalIgnoreCase)
                && string.Equals(table.Columns.GetValueOrDefault("id"), adopted.Columns.GetValueOrDefault("id"), StringComparison.OrdinalIgnoreCase);
}
