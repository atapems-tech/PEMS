using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1290 (E2 IA4a, Robust Flexible DEC: engine): the pure template and error-report builders of the generic staged import (parity item 26).
// Reused: the workbook shape of StrategyImportService.BuildTemplate (bold header row, one example row, fitted columns) and BuildErrorReport
// (Row, Reference, Status, Message; one line per message; rows not accepted or with messages), the `columns` forms of record.import.stage
// and its staged-import-row fields. Extended: the headers come from the import profile (the stage action's parameters), the texts are fa+en
// by culture and a Persian report reads right to left. Not wired: the record.import.template and .errors handlers are IA4b.

/// <summary>Builds the template workbook of an import profile and the error report of its staged rows. Pure: no database, no services.</summary>
public static class StagedImportFiles
{
    /// <summary>One column of the template: its header text, the field it fills, and its 1-based position when the profile fixes one.</summary>
    public sealed record TemplateColumn(string Header, string Field, int? Position);

    /// <summary>
    /// The columns of a profile, in profile order. The two forms of <c>columns</c> are read:
    /// the old one maps a source header (or a 1-based index) to a field (<c>"CompanyName": "companyName"</c>, AVL);
    /// the new one maps a field to its aliases, the first being the header to fill (<c>"code": ["Ticket No", "Code"]</c>), or to a 1-based index.
    /// </summary>
    public static IReadOnlyList<TemplateColumn> Columns(JsonObject parameters)
    {
        var list = new List<TemplateColumn>();
        if (parameters["columns"] is not JsonObject columns) return list;
        foreach (var (key, value) in columns)
        {
            switch (value)
            {
                case JsonValue v when v.TryGetValue<string>(out var field) && !string.IsNullOrWhiteSpace(field):
                    list.Add(int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var at) && at >= 1
                        ? new TemplateColumn(field.Trim(), field.Trim(), at)
                        : new TemplateColumn(key.Trim(), field.Trim(), null));
                    break;
                case JsonValue v when v.TryGetValue<int>(out var index) && index >= 1:
                    list.Add(new TemplateColumn(key, key, index));
                    break;
                case JsonArray aliases when aliases.Select(a => EntityJson.Str(a)).FirstOrDefault(a => !string.IsNullOrWhiteSpace(a)) is { } first:
                    list.Add(new TemplateColumn(first.Trim(), key, null));
                    break;
            }
        }
        return list;
    }

    /// <summary>
    /// The template workbook of a profile: the headers on the row the profile reads them from (<c>header.row</c>, else <c>skipRows</c>, else 1),
    /// then the <c>template.example</c> row (field to value) when given. A column fixed by position goes to that column; the others fill the
    /// free columns in order. The sheet is named by <c>sheets.name</c>, else "Import". Null when the profile has no usable column.
    /// </summary>
    public static byte[]? Template(JsonObject parameters)
    {
        var columns = Columns(parameters);
        if (columns.Count == 0) return null;

        var placed = new Dictionary<int, TemplateColumn>();
        foreach (var c in columns.Where(c => c.Position is not null)) placed.TryAdd(c.Position!.Value, c);
        var next = 1;
        foreach (var c in columns.Where(c => c.Position is null))
        {
            while (placed.ContainsKey(next)) next++;
            placed[next] = c;
        }

        var headerRow = HeaderRow(parameters);
        var example = (parameters["template"] as JsonObject)?["example"] as JsonObject;

        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet(SheetName(EntityJson.Str((parameters["sheets"] as JsonObject)?["name"])) ?? "Import");
        foreach (var (at, c) in placed)
        {
            ws.Cell(headerRow, at).Value = c.Header;
            if (example?[c.Field] is JsonValue ev && Text(ev) is { } text) ws.Cell(headerRow + 1, at).Value = text;
        }
        ws.Row(headerRow).Style.Font.Bold = true;
        ws.Columns().AdjustToContents();
        return Save(wb);
    }

    /// <summary>One staged row as the error report shows it. <see cref="Included"/> false means the row is not committed (excluded or rejected).</summary>
    public sealed record ReportRow(int RowNumber, string? Sheet, string? Reference, string Status, bool Included, IReadOnlyList<TranslatableText> Messages)
    {
        /// <summary>The staged-import-row fields <see cref="FromStaged"/> needs; all are on the shipped record type today.</summary>
        public static readonly IReadOnlyList<string> StagedFields = ["rowNumber", "identityKey", "classification", "decision", "validationErrors", "previewTitle"];

        /// <summary>
        /// A row of <c>staged-import-row</c>. The source row number and sheet are read from <c>sourceRowNumber</c> and <c>sheetName</c> when the row
        /// has them (IA3 adds those fields), else <c>rowNumber</c>. The reference is the preview title, else the identity key. The stored
        /// <c>validationErrors</c> ("a; b") give one message each, translated when they are the stage's own texts.
        /// </summary>
        public static ReportRow FromStaged(IReadOnlyDictionary<string, object?> row)
        {
            static string? S(object? v) => v is null ? null : Convert.ToString(v, CultureInfo.InvariantCulture) is { Length: > 0 } s ? s : null;
            var number = S(row.GetValueOrDefault("sourceRowNumber")) ?? S(row.GetValueOrDefault("rowNumber"));
            var messages = (S(row.GetValueOrDefault("validationErrors")) ?? "")
                .Split("; ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(StageMessage).ToList();
            return new ReportRow(
                int.TryParse(number, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0,
                S(row.GetValueOrDefault("sheetName")),
                S(row.GetValueOrDefault("previewTitle")) ?? S(row.GetValueOrDefault("identityKey")),
                S(row.GetValueOrDefault("classification")) ?? "",
                string.Equals(S(row.GetValueOrDefault("decision")), "Include", StringComparison.OrdinalIgnoreCase),
                messages);
        }
    }

    /// <summary>
    /// The error-report workbook: every row that is not included or has a message, one line per message (a row without a message gets one line
    /// with an empty message), with the headers, the known status texts and the sheet name in <paramref name="culture"/>. A Persian report reads
    /// right to left. A sheet column is added when any reported row names its sheet.
    /// </summary>
    public static byte[] ErrorReport(IEnumerable<ReportRow> rows, CultureInfo culture)
    {
        var reported = rows.Where(r => !r.Included || r.Messages.Count > 0).ToList();
        var withSheet = reported.Any(r => !string.IsNullOrEmpty(r.Sheet));

        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet(TranslatableText.Of(("en", "Errors"), ("fa", "خطاها")).Resolve(culture));
        ws.RightToLeft = culture.TextInfo.IsRightToLeft || culture.TwoLetterISOLanguageName is "fa" or "ar";

        var headers = new List<TranslatableText> { TranslatableText.Of(("en", "Row"), ("fa", "ردیف")) };
        if (withSheet) headers.Add(TranslatableText.Of(("en", "Sheet"), ("fa", "برگه")));
        headers.AddRange([TranslatableText.Of(("en", "Reference"), ("fa", "مرجع")), TranslatableText.Of(("en", "Status"), ("fa", "وضعیت")), TranslatableText.Of(("en", "Message"), ("fa", "پیام"))]);
        for (var i = 0; i < headers.Count; i++) ws.Cell(1, i + 1).Value = headers[i].Resolve(culture);
        ws.Row(1).Style.Font.Bold = true;

        var line = 2;
        foreach (var row in reported)
        {
            IReadOnlyList<TranslatableText> messages = row.Messages.Count == 0 ? [TranslatableText.Empty] : row.Messages;
            foreach (var message in messages)
            {
                var col = 1;
                ws.Cell(line, col++).Value = row.RowNumber;
                if (withSheet) ws.Cell(line, col++).Value = row.Sheet ?? "";
                ws.Cell(line, col++).Value = row.Reference ?? "";
                ws.Cell(line, col++).Value = StatusText(row.Status).Resolve(culture);
                ws.Cell(line, col).Value = message.Resolve(culture);
                line++;
            }
        }
        ws.Columns().AdjustToContents();
        return Save(wb);
    }

    private static readonly Dictionary<string, TranslatableText> Statuses = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Valid"] = TranslatableText.Of(("en", "Valid"), ("fa", "معتبر")),
        ["Invalid"] = TranslatableText.Of(("en", "Invalid"), ("fa", "نامعتبر")),
        ["DuplicateInFile"] = TranslatableText.Of(("en", "Duplicate in the file"), ("fa", "تکراری در فایل")),
        ["DuplicateExisting"] = TranslatableText.Of(("en", "Already exists"), ("fa", "از قبل موجود")),
        ["Committed"] = TranslatableText.Of(("en", "Committed"), ("fa", "ثبت‌شده")),
    };

    /// <summary>The fa+en text of a staged row status of the stage action; any other status (a profile's own) is shown as given.</summary>
    public static TranslatableText StatusText(string status) => Statuses.TryGetValue(status, out var t) ? t : TranslatableText.Literal(status);

    private static readonly Regex Required = new(@"^(?<field>[^:]+): required$", RegexOptions.CultureInvariant);
    private static readonly Regex InvalidValue = new(@"^(?<field>[^:]+): invalid value (?<value>'.*')$", RegexOptions.CultureInvariant | RegexOptions.Singleline);

    /// <summary>A stored stage message as fa+en: the stage's own texts ("field: required", "field: invalid value 'x'") are translated, others kept.</summary>
    public static TranslatableText StageMessage(string message)
    {
        if (Required.Match(message) is { Success: true } r)
            return TranslatableText.Of(("en", message), ("fa", r.Groups["field"].Value + ": الزامی است"));
        if (InvalidValue.Match(message) is { Success: true } v)
            return TranslatableText.Of(("en", message), ("fa", v.Groups["field"].Value + ": مقدار نامعتبر " + v.Groups["value"].Value));
        return TranslatableText.Literal(message);
    }

    private static int HeaderRow(JsonObject p)
    {
        if ((p["header"] as JsonObject)?["row"] is JsonValue hr && hr.TryGetValue<int>(out var row) && row >= 1) return row;
        if (p["skipRows"] is JsonValue sr && sr.TryGetValue<int>(out var skip) && skip >= 1) return skip;
        return 1;
    }

    private static string? Text(JsonValue v) =>
        v.TryGetValue<string>(out var s) ? s
        : v.TryGetValue<bool>(out var b) ? (b ? "true" : "false")
        : v.TryGetValue<decimal>(out var d) ? d.ToString(CultureInfo.InvariantCulture)
        : null;

    /// <summary>An Excel sheet name: at most 31 characters, none of <c>[]:*?/\</c>; null when nothing usable is left.</summary>
    private static string? SheetName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var clean = new string(name.Trim().Where(c => c is not ('[' or ']' or ':' or '*' or '?' or '/' or '\\')).ToArray()).Trim('\'').Trim();
        return clean.Length == 0 ? null : clean.Length > 31 ? clean[..31] : clean;
    }

    private static byte[] Save(XLWorkbook wb)
    {
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }
}
