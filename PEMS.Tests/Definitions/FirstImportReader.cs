using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>The reading of the first staged import (SCRUM-1197), kept beside the tests: <see cref="StagedImportReader"/> must still give the rows it gave. The product no longer has it.</summary>
internal static class FirstImportReader
{
    public sealed record RawRow(int RowNumber, IReadOnlyDictionary<string, string> Cells);

    /// <summary>Reads rows from an XLSX stream (ClosedXML) or a UTF-8 CSV stream (RFC 4180). Header row is row 1 (or <paramref name="skipRows"/>).</summary>
    public static List<RawRow> Read(Stream stream, string extension, int skipRows, int maxRows)
    {
        return string.Equals(extension, ".csv", StringComparison.OrdinalIgnoreCase)
            ? ReadCsv(stream, skipRows, maxRows)
            : ReadXlsx(stream, skipRows, maxRows);
    }

    private static List<RawRow> ReadXlsx(Stream stream, int skipRows, int maxRows)
    {
        using var workbook = new XLWorkbook(stream);
        var sheet = workbook.Worksheets.First();
        var lastRow = sheet.LastRowUsed()?.RowNumber() ?? 0;
        var lastCol = sheet.LastColumnUsed()?.ColumnNumber() ?? 0;
        if (lastRow == 0 || lastCol == 0) return [];
        if (lastRow - skipRows > maxRows) throw new InvalidOperationException($"maxRows:{maxRows}");

        var headers = new string[lastCol];
        if (skipRows >= 1)
            for (var c = 1; c <= lastCol; c++)
                headers[c - 1] = sheet.Cell(skipRows, c).GetString().Trim();

        var rows = new List<RawRow>();
        for (var r = skipRows + 1; r <= lastRow; r++)
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var any = false;
            for (var c = 1; c <= lastCol; c++)
            {
                var val = sheet.Cell(r, c).GetString().Trim();
                if (val.Length > 0) any = true;
                dict[c.ToString(CultureInfo.InvariantCulture)] = val;
                if (headers[c - 1].Length > 0) dict[headers[c - 1]] = val;
            }
            if (any) rows.Add(new RawRow(r, dict));
        }
        return rows;
    }

    private static List<RawRow> ReadCsv(Stream stream, int skipRows, int maxRows)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        var all = StagedImportParser.ParseCsvRows(reader, maxRows + skipRows + 2);
        if (all.Count == 0) return [];
        if (all.Count - skipRows > maxRows) throw new InvalidOperationException($"maxRows:{maxRows}");

        var headers = skipRows >= 1 && skipRows <= all.Count
            ? all[skipRows - 1].Select(h => h.Trim()).ToArray()
            : [];

        var rows = new List<RawRow>();
        for (var i = skipRows; i < all.Count; i++)
        {
            var cols = all[i];
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var any = false;
            for (var c = 0; c < cols.Count; c++)
            {
                var val = cols[c].Trim();
                if (val.Length > 0) any = true;
                dict[(c + 1).ToString(CultureInfo.InvariantCulture)] = val;
                if (c < headers.Length && headers[c].Length > 0) dict[headers[c]] = val;
            }
            if (any) rows.Add(new RawRow(i + 1, dict));
        }
        return rows;
    }
}
