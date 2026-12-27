using System.Reflection;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>
/// the rows of a reference-data list that come from a data file shipped with the product (<c>"file": { "name": "shop.colour.xlsx", "columns": ["code", "name"]
/// }</c>, a file of PEMS.Persistence/Definitions/Data): the first sheet, a heading row, then one row per line with the field of each column. For a long list
/// that would make the definition itself unreadable. A line without its first column is skipped. The rows are handled like the rows written in the list.
/// </summary>
public static class SeedFiles
{
    public const string Prefix = "PEMS.DefinitionData.";
    public const int MaxRows = 100_000;
    private static readonly Assembly Shipped = typeof(PEMSDbContext).Assembly;

    /// <summary>The names of the shipped data files.</summary>
    public static IReadOnlyList<string> Names()
        => Shipped.GetManifestResourceNames().Where(n => n.StartsWith(Prefix, StringComparison.Ordinal)).Select(n => n[Prefix.Length..]).ToList();

    /// <summary>The rows of <paramref name="file"/>; null when the product ships no file of that name.</summary>
    public static IReadOnlyList<ShippedRow>? Rows(SeedFile file)
    {
        using var stream = Shipped.GetManifestResourceStream(Prefix + file.Name);
        if (stream is null) return null;
        var lines = StagedImportReader.Lines(stream, file.Columns.Count, 1, [], MaxRows) ?? [];
        return lines.Where(l => l.Cells[0].Length > 0)
            .Select(l => new ShippedRow("row-" + l.Row, DataOwners.Platform,
                file.Columns.Select((c, i) => (c, l.Cells[i])).Where(v => v.Item2.Length > 0)
                .ToDictionary(v => v.c, v => (string?)v.Item2, StringComparer.Ordinal)))
            .ToList();
    }
}
