using System.Globalization;
using ClosedXML.Excel;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>The sheets of a workbook and the lines of a text file as one grid of cells.</summary>
public static partial class StagedImportReader
{
    /// <summary>A date field: a typed date cell as a date; a text date parsed invariant first, then in the current culture; other text as written (history
    /// import).</summary>
    private static string DateText(IGrid grid, int r, int c)
    {
        if (grid.Date(r, c) is { } typed) return typed.ToString("s", CultureInfo.InvariantCulture);
        var text = grid.Text(r, c);
        if (text.Length == 0) return text;
        return DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            || DateTime.TryParse(text, CultureInfo.CurrentCulture, DateTimeStyles.None, out d)
            ? d.ToString("s", CultureInfo.InvariantCulture)
            : text;
    }

    /// <summary>A date cell as ISO text: a typed date, else a text date parsed in the current culture; null when it is no date.</summary>
    private static string? TryDate(IGrid grid, int r, int c)
    {
        if (grid.Date(r, c) is { } typed) return typed.ToString("s", CultureInfo.InvariantCulture);
        var text = grid.Text(r, c);
        return text.Length > 0 && DateTime.TryParse(text, CultureInfo.CurrentCulture, DateTimeStyles.None, out var d)
            ? d.ToString("s", CultureInfo.InvariantCulture) : null;
    }

    private interface IGrid
    {
        string Name { get; }
        int LastRow { get; }
        int LastCol { get; }
        string Text(int row, int col);
        DateTime? Date(int row, int col);
        int RowNumber(int row);
    }

    private sealed class SheetGrid(IXLWorksheet sheet) : IGrid
    {
        public string Name => sheet.Name;
        public int LastRow { get; } = sheet.LastRowUsed()?.RowNumber() ?? 0;
        public int LastCol { get; } = sheet.LastColumnUsed()?.ColumnNumber() ?? 0;
        public string Text(int row, int col) => TextOf(sheet.Cell(row, col));
        public DateTime? Date(int row, int col) => sheet.Cell(row, col) is { DataType: XLDataType.DateTime } cell ? cell.GetDateTime() : null;
        public int RowNumber(int row) => row;
    }

    /// <summary>A CSV file as one sheet; blank lines are dropped by the parser, so a row number counts the non-blank lines (as the old reader did).</summary>
    private sealed class CsvGrid(List<List<string>> lines) : IGrid
    {
        public string Name => "csv";
        public int LastRow => lines.Count;
        public int LastCol { get; } = lines.Count == 0 ? 0 : lines.Max(l => l.Count);
        public string Text(int row, int col) => row <= lines.Count && col <= lines[row - 1].Count ? lines[row - 1][col - 1].Trim() : "";
        public DateTime? Date(int row, int col) => null;
        public int RowNumber(int row) => row;
    }
}
