using System.Text.Json.Nodes;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1398: the label of an option may show a label of the row a lookup field points to: <c>"label": "{number} - {vendor.Name}"</c>. That part is the value a grid sorts such a column by
/// (<see cref="RecordLabelColumns"/>, with its rights: a label the reader may not see is left out), so the database orders and searches the options by the whole label.
/// </summary>
public static class RecordOptionLabels
{
    /// <summary>The column of a label the reader may not see.</summary>
    public const string Unseen = "NULL";

    /// <summary>The fields of the model itself a label reads: a field, or the lookup field of a part.</summary>
    public static IEnumerable<string> Own(string label) => RecordLookups.Names(label).Select(n => n.Split('.')[0]);

    /// <summary>Whether a label is a field name, or a template of field names and <c>lookup.label</c> parts.</summary>
    public static bool IsLabel(string? label)
        => RecordSql.IsName(label) || EntityLabel.IsTemplate(label) && RecordLookups.Names(label!) is { Count: > 0 } names
            && names.All(n => RecordSql.IsName(n) || RecordGridProvider.LabelSort(n) is { } part && RecordSql.IsName(part.Lookup) && RecordLookups.IsName(part.Field))
            && !names.Aggregate(label!, (text, n) => text.Replace("{" + n + "}", "", StringComparison.Ordinal)).AsSpan().ContainsAny('{', '}');

    /// <summary>The start check of the <c>lookup.label</c> parts: a lookup of the model, and a label its row has or the model gives.</summary>
    public static IEnumerable<string> Problems(string where, string label, RecordType type, IReadOnlyDictionary<string, RecordType> types)
        => RecordLookups.Names(label).Where(n => RecordGridProvider.LabelSort(n) is { } part && !Fits(type.Field(part.Lookup), part.Field, types))
            .Select(n => $"{where}: '{n}' of the label is not a label of a lookup of {type.Key}.");

    private static bool Fits(RecordField? lookup, string label, IReadOnlyDictionary<string, RecordType> types)
        => lookup is { Type: "lookup", Target: { } target } && (RecordEntityLookups.EntityName(target) is { } entity
            ? ModelLabelWith.Covers(lookup, entity, label) : types.TryGetValue(target, out var row) && RecordFields.Of(row, label) is not null);

    /// <summary>The SQL of each name of a label as the reader sees it.</summary>
    public static async Task<IReadOnlyDictionary<string, string>> SqlAsync(IServiceProvider services, RecordType type, string label, IReadOnlySet<string> hidden, IReadOnlyCollection<string> roles, string culture, CancellationToken ct)
    {
        var shown = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in RecordLookups.Names(label))
        {
            var part = RecordGridProvider.LabelSort(name);
            if (hidden.Contains(part?.Lookup ?? name)) shown[name] = Unseen;
            else if (part is not { } asked) shown[name] = RecordFields.Shown(type, name, culture);
            else shown[name] = await RecordLabelColumns.SqlAsync(services, type, [new JsonObject { ["name"] = name, ["field"] = asked.Lookup, ["label"] = asked.Field }], name, [asked.Lookup], roles, culture, ct) ?? Unseen;
        }
        return shown;
    }
}
