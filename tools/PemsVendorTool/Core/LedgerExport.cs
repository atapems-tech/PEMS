using ClosedXML.Excel;

namespace PemsVendorTool.Core;

/// <summary>The issued licences as a table, in CSV and in Excel: one list of columns for both.</summary>
public static class LedgerExport
{
    private static readonly (string Name, Func<LedgerRow, object?> Value)[] Columns =
    [
        ("issue_seq", r => r.IssueSeq), ("licence_id", r => r.LicenceId), ("customer", r => r.CustomerRef), ("install_id", r => r.InstallId),
        ("fp_hash", r => r.FpHash), ("key_id", r => r.SigningKeyId), ("edition", r => r.Edition), ("modules", r => r.Modules), ("type", r => r.Type),
        ("not_before", r => r.NotBefore), ("not_after", r => r.NotAfter), ("updates_until", r => r.UpdatesUntil), ("status", r => r.Status),
        ("issued_utc", r => r.IssuedUtc), ("request_nonce", r => r.RequestNonce), ("transfer_count", r => r.TransferCount),
        ("test", r => r.Test ? "yes" : null), ("note", r => r.Note),
    ];

    public static string ToCsv(IEnumerable<LedgerRow> rows)
    {
        var lines = rows.Select(row => string.Join(",", Columns.Select(c => Csv(c.Value(row))))).Prepend(string.Join(",", Columns.Select(c => c.Name)));
        return string.Join("\n", lines) + "\n";
    }

    /// <summary>A workbook with one sheet. Text is written as text, so nothing in it runs as a formula.</summary>
    public static byte[] ToExcel(IEnumerable<LedgerRow> rows)
    {
        using var book = new XLWorkbook();
        var sheet = book.AddWorksheet("Licences");
        for (var at = 0; at < Columns.Length; at++) sheet.Cell(1, at + 1).Value = Columns[at].Name;
        var line = 1;
        foreach (var row in rows)
        {
            line++;
            for (var at = 0; at < Columns.Length; at++)
                sheet.Cell(line, at + 1).Value = Columns[at].Value(row) switch
                {
                    null => Blank.Value,
                    DateTimeOffset date => date.UtcDateTime,
                    long number => number,
                    int number => number,
                    var text => text.ToString()!,
                };
        }
        sheet.Row(1).Style.Font.Bold = true;
        sheet.SheetView.FreezeRows(1);
        using var bytes = new MemoryStream();
        book.SaveAs(bytes);
        return bytes.ToArray();
    }

    private static string Csv(object? value) => value switch
    {
        long or int => value.ToString()!,
        DateTimeOffset date => $"\"{Ledger.Iso(date)}\"",
        _ => $"\"{value?.ToString()?.Replace("\"", "\"\"")}\"",
    };
}
