using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1288 (E2-A, slice IA1; Robust Flexible DEC, generic engine): the staged import reader v2. Pure: it turns an XLSX or CSV stream and the
/// reader part of a <c>record.import.stage</c> profile into rows of field texts, with no database and no record type. It carries the reading rules
/// of the old per-pipeline importers as data: the sheet choice (all, first, named, most rows, skip words), the header row (fixed, or detected
/// by key words with the best score), header aliases after normalising, columns by position, a skip-row-when-blank field, typed and text dates,
/// unrecognised columns per sheet and the sheet name as a field value. Not wired yet: IA3 maps its <see cref="Row"/> to the classifier's input.
/// It reuses <see cref="StagedImportParser.ParseCsvRows"/> for CSV and keeps the old reading of the AVL stage unchanged.
/// </summary>
public static class StagedImportReader
{
    public const string RefusedSheetNotFound = "sheet-not-found";
    public const string RefusedHeaderMissing = "header-missing";
    public const string RefusedMaxRows = "max-rows";
    public const string RefusedUnreadable = "unreadable";

    /// <summary>One source column for a field: the header aliases tried in order, each also read as a 1-based column number when it is all digits.</summary>
    public sealed record Column(string Field, IReadOnlyList<string> Sources);

    /// <summary>Header detection: the first <paramref name="Scan"/> rows are scored by key words; <paramref name="Contains"/> counts a cell that contains a key, else only a cell equal to it.</summary>
    public sealed record HeaderDetect(int Scan, IReadOnlyList<string> Keys, bool Contains);

    /// <summary>The reader part of an import profile.</summary>
    public sealed record Options
    {
        /// <summary><c>all</c>, <c>first</c>, <c>named</c> or <c>most-rows</c>.</summary>
        public string SheetMode { get; init; } = "first";
        public string? SheetName { get; init; }
        /// <summary>SCRUM-1250 (wave 2, E1-a): in mode <c>first</c> a sheet whose name contains one of these words (case-insensitive) is taken before the first sheet.</summary>
        public IReadOnlyList<string> SheetPrefer { get; init; } = [];
        /// <summary>SCRUM-1250 (wave 2, E1-a): the repeated column blocks (<see cref="StagedImportGroups"/>); each becomes the child rows of its data row.</summary>
        public IReadOnlyList<StagedImportGroups.Spec> Groups { get; init; } = [];
        /// <summary>Sheets whose name contains one of these words (case-insensitive) are not read, except a sheet chosen by name.</summary>
        public IReadOnlyList<string> SkipSheetWords { get; init; } = [];
        /// <summary>The header row when <see cref="Detect"/> is null; 0 means no header row (columns by position only).</summary>
        public int HeaderRow { get; init; } = 1;
        public HeaderDetect? Detect { get; init; }
        /// <summary><c>skip-sheet</c> or <c>refuse</c>; null means refuse for one sheet and skip-sheet for mode all.</summary>
        public string? Missing { get; init; }
        /// <summary>SCRUM-1250 (wave 2, MDR): a blank header cell (a merged heading) takes the header of the nearest filled cell to its left.</summary>
        public bool FillBlankHeaders { get; init; }
        /// <summary>SCRUM-1250 (wave 2, MDR): a header that stands over several columns reads the last filled one (<c>last</c>), not the first.</summary>
        public bool RepeatedLast { get; init; }
        /// <summary>Fields whose column must be in the header row.</summary>
        public IReadOnlyList<string> RequiredHeaders { get; init; } = [];
        public IReadOnlyList<Column> Columns { get; init; } = [];
        /// <summary>A row whose value for this field is blank is skipped silently.</summary>
        public string? SkipRowWhenBlank { get; init; }
        /// <summary>SCRUM-1350 (ERP round 1): <c>skipRowWhen: { "allBlank": [fields] }</c>: a row whose listed fields are all blank is skipped without a word.</summary>
        public IReadOnlyList<string> SkipRowWhenAllBlank { get; init; } = [];
        /// <summary>A field that takes the sheet name.</summary>
        public string? SheetField { get; init; }
        /// <summary>Fields read as dates: a typed date cell, else a text date parsed invariant first, then in the current culture.</summary>
        public IReadOnlyCollection<string> DateFields { get; init; } = [];
        public int MaxRows { get; init; } = StagedImportStageAction.DefaultMaxRows;

        public bool SkipMissingSheet => Missing is { } m ? m == "skip-sheet" : SheetMode == "all";

        /// <summary>
        /// Reads the options from the stage action's parameters: <c>sheets</c>, <c>header</c> (<c>row</c>, <c>detect</c>, <c>missing</c>, <c>required</c>),
        /// <c>columns</c> (the old form source to field, or field to aliases or to a 1-based number), <c>skipRowWhen</c>, <c>sheetField</c>,
        /// <c>skipRows</c> and <c>maxRows</c>. The date fields come from the target record type (IA3 passes them). Validation is the stage action's.
        /// </summary>
        public static Options From(JsonObject? parameters, IEnumerable<string>? dateFields = null)
        {
            var p = parameters ?? [];
            var sheets = p["sheets"] as JsonObject;
            var header = p["header"] as JsonObject;
            var detect = header?["detect"] as JsonObject;
            return new Options
            {
                SheetMode = Str(sheets?["mode"]) ?? "first",
                SheetName = Str(sheets?["name"]),
                SheetPrefer = EntityJson.Names(sheets?["prefer"]),
                Groups = StagedImportGroups.From(p),
                SkipSheetWords = EntityJson.Names(sheets?["skip"]),
                HeaderRow = WholeNumber(header?["row"]) ?? WholeNumber(p["skipRows"]) ?? 1,
                Detect = detect is null ? null : new HeaderDetect(
                    WholeNumber(detect["scan"]) ?? 6,
                    EntityJson.Names(detect["keys"]).Select(NormaliseHeader).Where(k => k.Length > 0).ToList(),
                    Str(detect["match"]) == "contains"),
                Missing = Str(header?["missing"]),
                FillBlankHeaders = On(header?["fillBlank"]),
                RepeatedLast = Str(header?["repeated"]) == "last",
                RequiredHeaders = EntityJson.Names(header?["required"]),
                Columns = ColumnsOf(p["columns"] as JsonObject),
                SkipRowWhenBlank = Str((p["skipRowWhen"] as JsonObject)?["blank"]),
                SkipRowWhenAllBlank = EntityJson.Names((p["skipRowWhen"] as JsonObject)?["allBlank"]),
                SheetField = Str(p["sheetField"]),
                DateFields = (dateFields ?? []).ToHashSet(StringComparer.Ordinal),
                MaxRows = WholeNumber(p["maxRows"]) ?? StagedImportStageAction.DefaultMaxRows,
            };
        }

        private static List<Column> ColumnsOf(JsonObject? columns)
        {
            var result = new List<Column>();
            if (columns is null) return result;
            // several sources of one field (in either form) are tried in their order
            void Add(string field, IEnumerable<string> sources)
            {
                var list = sources.Where(s => s.Length > 0).ToList();
                if (field.Length == 0 || list.Count == 0) return;
                var at = result.FindIndex(c => c.Field == field);
                if (at < 0) result.Add(new Column(field, list));
                else result[at] = result[at] with { Sources = [.. result[at].Sources, .. list] };
            }
            foreach (var (key, node) in columns)
            {
                switch (node)
                {
                    // the new form: field to a list of aliases, or to a 1-based column number
                    case JsonArray aliases:
                        Add(key, EntityJson.Names(aliases));
                        break;
                    case JsonValue v when v.TryGetValue<int>(out var index):
                        Add(key, [index.ToString(CultureInfo.InvariantCulture)]);
                        break;
                    // the old form (AVL): source header or column number to field
                    case JsonValue v when Str(v) is { } field:
                        Add(field, [key]);
                        break;
                }
            }
            return result;
        }
    }

    /// <summary>A data row: its sheet, its 1-based row number in the source, the field texts and the raw cells (by header text and by column number).</summary>
    public sealed record Row(string Sheet, int RowNumber, IReadOnlyDictionary<string, string> Values, IReadOnlyDictionary<string, string> Cells,
        IReadOnlyDictionary<string, IReadOnlyList<IReadOnlyDictionary<string, string>>>? Groups = null);

    /// <summary>A sheet that was read: its header row (0 when none) and its header texts that no column of the profile names.</summary>
    /// <param name="Headers">SCRUM-1250 (ERP round 1): the header text of each column as written (index 0 is column 1), for the cells a profile keeps (<see cref="StagedImportUse.Cells"/>).</param>
    public sealed record Sheet(string Name, int HeaderRow, IReadOnlyList<string> UnrecognisedColumns, IReadOnlyList<string>? Headers = null);

    /// <summary>The rows and sheets read, the sheets skipped, or a refusal of the whole file (fa and en).</summary>
    public sealed record Result(IReadOnlyList<Row> Rows, IReadOnlyList<Sheet> Sheets, IReadOnlyList<string> SkippedSheets, string? RefusalCode, TranslatableText? Refusal)
    {
        public bool Refused => RefusalCode is not null;
    }

    private static Result Refuse(string code, TranslatableText message) => new([], [], [], code, message);

    /// <summary>The header text compared with aliases and key words: lower case, without spaces, <c>.</c>, <c>&amp;</c>, <c>_</c>, <c>-</c>, tabs and newlines.</summary>
    public static string NormaliseHeader(string? raw)
    {
        if (string.IsNullOrEmpty(raw)) return "";
        var sb = new StringBuilder(raw.Length);
        foreach (var ch in raw)
            if (ch is not (' ' or '.' or '&' or '_' or '-' or '\n' or '\r' or '\t') && !char.IsWhiteSpace(ch))
                sb.Append(char.ToLowerInvariant(ch));
        return sb.ToString();
    }

    /// <summary>Reads an XLSX (or XLSM) or a CSV stream with the given options.</summary>
    public static Result Read(Stream stream, string extension, Options options)
    {
        try
        {
            if (string.Equals(extension, ".csv", StringComparison.OrdinalIgnoreCase))
            {
                using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
                var lines = StagedImportParser.ParseCsvRows(reader, options.MaxRows + Math.Max(options.HeaderRow, options.Detect?.Scan ?? 0) + 2);
                return ReadGrids([new CsvGrid(lines)], options);
            }
            using var workbook = new XLWorkbook(stream);
            return ReadGrids(workbook.Worksheets.Select(ws => (IGrid)new SheetGrid(ws)).ToList(), options);
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or IOException or FormatException)
        {
            return Refuse(RefusedUnreadable, Msg("The file could not be read as XLSX or CSV.", "فایل به‌عنوان اکسل یا CSV خوانده نشد."));
        }
    }

    /// <summary>
    /// The lines of the first sheet as texts per column, with their row number, for a list whose columns have a fixed order: <paramref name="skipRows"/> rows, a heading that starts with one of
    /// the words of <paramref name="heading"/> and the empty lines are left out. Null when there are more than <paramref name="maxRows"/>.
    /// </summary>
    public static List<(int Row, string[] Cells)>? Lines(Stream workbookStream, int columns, int skipRows, IReadOnlyList<string> heading, int maxRows)
    {
        using var workbook = new XLWorkbook(workbookStream);
        var sheet = workbook.Worksheets.First();
        var lines = new List<(int, string[])>();
        if (sheet.RangeUsed() is not { } used) return lines;
        var grid = new SheetGrid(sheet);
        var (start, left) = (used.FirstRow().RowNumber() + skipRows, used.FirstColumn().ColumnNumber());
        for (var r = start; r <= grid.LastRow; r++)
        {
            var cells = Enumerable.Range(left, columns).Select(c => grid.Text(r, c)).ToArray();
            if (r == start && heading.Contains(cells[0], StringComparer.OrdinalIgnoreCase) || cells.All(c => c.Length == 0)) continue;
            lines.Add((r, cells));
            if (lines.Count > maxRows) return null;
        }
        return lines;
    }

    /// <summary>What the header row of a sheet says: the text and the normalised header of each column (from 1; "" without a header), the columns of each field and the repeated blocks of each group (E1-a).</summary>
    private sealed record Layout(int HeaderRow, string[] Texts, string[] Headers, Dictionary<string, List<int>> Columns, Dictionary<string, IReadOnlyList<StagedImportGroups.Block>> Blocks);

    private static Result ReadGrids(IReadOnlyList<IGrid> all, Options o)
    {
        var chosen = Chosen(all, o);
        if (chosen is null) return Refuse(RefusedSheetNotFound, Msg($"The sheet '{o.SheetName}' was not found in the file.", $"شیت «{o.SheetName}» در فایل پیدا نشد."));
        var dataRows = 0;
        var rows = new List<Row>();
        var sheets = new List<Sheet>();
        var skipped = new List<string>();
        foreach (var grid in chosen)
        {
            // a sheet with no used column, or a header but fewer than two used rows, has no data (Equipment, MDR)
            var empty = grid.LastCol == 0 || grid.LastRow == 0 || (o.Detect is not null || o.HeaderRow > 0) && grid.LastRow < 2;
            var headerRow = empty ? 0 : o.Detect is { } detect ? DetectHeader(grid, detect, Math.Min(grid.LastRow, detect.Scan), grid.LastCol) : Math.Max(o.HeaderRow, 0);
            if (empty || headerRow > 0 && headerRow >= grid.LastRow)
            {
                skipped.Add(grid.Name);
                continue;
            }
            var layout = LayoutOf(grid, headerRow, o);
            if (Missing(grid, layout, o) is { } missing)
            {
                if (!o.SkipMissingSheet) return Refuse(RefusedHeaderMissing, missing);
                skipped.Add(grid.Name);
                continue;
            }
            var used = layout.Columns.Values.SelectMany(c => c).ToHashSet();
            sheets.Add(new Sheet(grid.Name, headerRow, layout.Texts.Where((text, c) => text.Length > 0 && !used.Contains(c)).ToList(), headerRow > 0 ? layout.Texts.Skip(1).ToList() : null));

            dataRows += grid.LastRow - headerRow;
            if (dataRows > o.MaxRows) return Refuse(RefusedMaxRows, Msg($"The file exceeds the maximum of {o.MaxRows} rows.", $"تعداد ردیف‌های فایل از سقف {o.MaxRows} بیشتر است."));
            for (var r = headerRow + 1; r <= grid.LastRow; r++)
                if (ReadRow(grid, r, layout, o) is { } row) rows.Add(row);
        }
        return new Result(rows, sheets, skipped, null, null);
    }

    /// <summary>The sheets the profile reads, null when its named sheet is not there. A named sheet is taken even when its name holds a skip word; the other modes leave such sheets out first.</summary>
    private static List<IGrid>? Chosen(IReadOnlyList<IGrid> all, Options o)
    {
        static bool Holds(IGrid grid, IReadOnlyList<string> words) => words.Any(w => w.Length > 0 && grid.Name.Contains(w, StringComparison.OrdinalIgnoreCase));
        if (o.SheetMode == "named") return all.FirstOrDefault(g => string.Equals(g.Name, o.SheetName?.Trim(), StringComparison.OrdinalIgnoreCase)) is { } named ? [named] : null;
        var candidates = all.Where(g => !Holds(g, o.SkipSheetWords));
        return o.SheetMode switch
        {
            "all" => candidates.ToList(),
            // the most used rows; OrderByDescending is stable, so on a tie the first sheet in workbook order wins (MRS)
            "most-rows" => candidates.OrderByDescending(g => g.LastRow).Take(1).ToList(),
            _ => candidates.OrderByDescending(g => Holds(g, o.SheetPrefer)).Take(1).ToList(),
        };
    }

    private static Layout LayoutOf(IGrid grid, int headerRow, Options o)
    {
        var texts = new string[grid.LastCol + 1];
        var headers = new string[grid.LastCol + 1];
        Array.Fill(texts, "");
        Array.Fill(headers, "");
        var columnsOf = new Dictionary<string, List<int>>(StringComparer.Ordinal);   // header to its columns; on a repeated header the first column wins (Equipment)
        for (var c = 1; headerRow > 0 && c <= grid.LastCol; c++)
        {
            texts[c] = grid.Text(headerRow, c);
            headers[c] = NormaliseHeader(texts[c]);
            if (headers[c].Length == 0 && o.FillBlankHeaders) headers[c] = headers[c - 1];   // with fillBlank a blank header is the one to its left
            if (headers[c].Length == 0) continue;
            if (!columnsOf.TryGetValue(headers[c], out var columns)) columnsOf[headers[c]] = columns = [];
            columns.Add(c);
        }
        return new Layout(headerRow, texts, headers, o.Columns.ToDictionary(col => col.Field, col => Resolve(col, columnsOf, grid.LastCol, o.RepeatedLast), StringComparer.Ordinal),
            o.Groups.ToDictionary(g => g.Name, g => StagedImportGroups.Blocks(g, headers, grid.LastCol), StringComparer.Ordinal));
    }

    private static TranslatableText? Missing(IGrid grid, Layout layout, Options o)
    {
        if (o.Detect is not null && layout.HeaderRow == 0) return Msg($"No header row was found in the sheet '{grid.Name}'.", $"ردیف عنوان در شیت «{grid.Name}» پیدا نشد.");
        var missing = string.Join(", ", o.RequiredHeaders.Where(f => layout.Columns.GetValueOrDefault(f) is not { Count: > 0 }));
        return missing.Length == 0 ? null : Msg($"The sheet '{grid.Name}' is missing the columns: {missing}.", $"ستون‌های زیر در شیت «{grid.Name}» نیستند: {missing}.");
    }

    /// <summary>One line of a sheet; null for a blank line and one the profile leaves out (<c>skipRowWhen</c>).</summary>
    private static Row? ReadRow(IGrid grid, int r, Layout layout, Options o)
    {
        var cells = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var any = false;
        for (var c = 1; c <= grid.LastCol; c++)
        {
            var text = grid.Text(r, c);
            any |= text.Length > 0;
            cells[c.ToString(CultureInfo.InvariantCulture)] = text;
            if (layout.Texts[c].Length > 0) cells[layout.Texts[c]] = text;
        }
        if (!any) return null;

        string Text(string field, int c) => o.DateFields.Contains(field) ? DateText(grid, r, c) : grid.Text(r, c);
        // the first source with a value wins (Equipment GetByHeader)
        var values = layout.Columns.ToDictionary(x => x.Key, x => x.Value.Select(c => Text(x.Key, c)).FirstOrDefault(v => v.Length > 0) ?? "", StringComparer.Ordinal);
        if (o.SheetField is { Length: > 0 } sheetField) values[sheetField] = grid.Name;
        // a group's lead column is the one just before its first block (the plan date that sits in front of the first revision), read as a field of the row
        foreach (var g in o.Groups)
            if (g.Lead is { Length: > 0 } lead && layout.Blocks[g.Name] is [{ Start: > 1 } first, ..]) values[lead] = Text(lead, first.Start - 1);
        if (o.SkipRowWhenBlank is { } key && values.GetValueOrDefault(key) is null or "") return null;
        if (o.SkipRowWhenAllBlank.Count > 0 && o.SkipRowWhenAllBlank.All(f => string.IsNullOrWhiteSpace(values.GetValueOrDefault(f)))) return null;

        var groups = o.Groups.Count == 0 ? null
            : o.Groups.ToDictionary(g => g.Name, g => StagedImportGroups.Extract(g, layout.Blocks[g.Name], layout.Headers, c => grid.Text(r, c), c => TryDate(grid, r, c)), StringComparer.Ordinal);
        return new Row(grid.Name, grid.RowNumber(r), values, cells, groups);
    }

    /// <summary>The columns of a profile column: each alias by its normalised header, else, when it is all digits, by column number.</summary>
    private static List<int> Resolve(Column column, Dictionary<string, List<int>> headerMap, int lastCol, bool repeatedLast)
    {
        var result = new List<int>();
        foreach (var source in column.Sources)
        {
            if (headerMap.TryGetValue(NormaliseHeader(source), out var found)) result.AddRange(repeatedLast ? found.AsEnumerable().Reverse() : found.Take(1));
            else if (int.TryParse(source, NumberStyles.None, CultureInfo.InvariantCulture, out var index) && index >= 1 && index <= lastCol) result.Add(index);
        }
        return result;
    }

    /// <summary>The best-scoring row of the first <paramref name="scan"/> rows; the earlier row wins a tie (strict greater), 0 when no cell scores (Equipment FindHeaderRow).</summary>
    private static int DetectHeader(IGrid grid, HeaderDetect detect, int scan, int lastCol)
    {
        int bestRow = 0, bestScore = 0;
        for (var r = 1; r <= scan; r++)
        {
            var score = 0;
            for (var c = 1; c <= lastCol; c++)
            {
                var h = NormaliseHeader(grid.Text(r, c));
                if (h.Length == 0) continue;
                if (detect.Keys.Any(k => detect.Contains ? h.Contains(k, StringComparison.Ordinal) : h == k)) score++;
            }
            if (score > bestScore) { bestScore = score; bestRow = r; }
        }
        return bestRow;
    }

    /// <summary>A date field: a typed date cell as a date; a text date parsed invariant first, then in the current culture; other text as written (history import).</summary>
    private static string DateText(IGrid grid, int r, int c)
    {
        if (grid.Date(r, c) is { } typed) return typed.ToString("s", CultureInfo.InvariantCulture);
        var text = grid.Text(r, c);
        if (text.Length == 0) return text;
        return DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) || DateTime.TryParse(text, CultureInfo.CurrentCulture, DateTimeStyles.None, out d)
            ? d.ToString("s", CultureInfo.InvariantCulture)
            : text;
    }

    /// <summary>A date cell as ISO text: a typed date, else a text date parsed in the current culture; null when it is no date.</summary>
    private static string? TryDate(IGrid grid, int r, int c)
    {
        if (grid.Date(r, c) is { } typed) return typed.ToString("s", CultureInfo.InvariantCulture);
        var text = grid.Text(r, c);
        return text.Length > 0 && DateTime.TryParse(text, CultureInfo.CurrentCulture, DateTimeStyles.None, out var d) ? d.ToString("s", CultureInfo.InvariantCulture) : null;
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

    /// <summary>The text of a cell, the same in every language: a whole number without decimals or an exponent (10100), another number with up to nine decimals, else the trimmed text.</summary>
    private static string TextOf(IXLCell cell)
        => cell.DataType == XLDataType.Number ? cell.GetDouble().ToString("0.#########", CultureInfo.InvariantCulture) : cell.GetString().Trim();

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
