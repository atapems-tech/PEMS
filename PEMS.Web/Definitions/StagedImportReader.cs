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
                SheetMode = EntityJson.Str(sheets?["mode"]) ?? "first",
                SheetName = EntityJson.Str(sheets?["name"]),
                SheetPrefer = EntityJson.Names(sheets?["prefer"]),
                Groups = StagedImportGroups.From(p),
                SkipSheetWords = EntityJson.Names(sheets?["skip"]),
                HeaderRow = Int(header?["row"]) ?? Int(p["skipRows"]) ?? 1,
                Detect = detect is null ? null : new HeaderDetect(
                    Int(detect["scan"]) ?? 6,
                    EntityJson.Names(detect["keys"]).Select(NormaliseHeader).Where(k => k.Length > 0).ToList(),
                    EntityJson.Str(detect["match"]) == "contains"),
                Missing = EntityJson.Str(header?["missing"]),
                FillBlankHeaders = header?["fillBlank"] is JsonValue fb && fb.TryGetValue<bool>(out var fill) && fill,
                RepeatedLast = EntityJson.Str(header?["repeated"]) == "last",
                RequiredHeaders = EntityJson.Names(header?["required"]),
                Columns = ColumnsOf(p["columns"] as JsonObject),
                SkipRowWhenBlank = EntityJson.Str((p["skipRowWhen"] as JsonObject)?["blank"]),
                SkipRowWhenAllBlank = EntityJson.Names((p["skipRowWhen"] as JsonObject)?["allBlank"]),
                SheetField = EntityJson.Str(p["sheetField"]),
                DateFields = (dateFields ?? []).ToHashSet(StringComparer.Ordinal),
                MaxRows = Int(p["maxRows"]) ?? StagedImportStageAction.DefaultMaxRows,
            };
        }

        private static int? Int(JsonNode? node) => node is JsonValue v && v.TryGetValue<int>(out var i) ? i : null;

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
                    case JsonValue v when EntityJson.Str(v) is { } field:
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

    private static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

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

    private static Result ReadGrids(IReadOnlyList<IGrid> all, Options o)
    {
        // which sheets: a named sheet is taken even when its name holds a skip word; the other modes leave such sheets out first
        List<IGrid> chosen;
        if (o.SheetMode == "named")
        {
            var named = all.FirstOrDefault(g => string.Equals(g.Name, o.SheetName?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (named is null)
                return Refuse(RefusedSheetNotFound, Msg($"The sheet '{o.SheetName}' was not found in the file.", $"شیت «{o.SheetName}» در فایل پیدا نشد."));
            chosen = [named];
        }
        else
        {
            var candidates = all.Where(g => !o.SkipSheetWords.Any(w => w.Length > 0 && g.Name.Contains(w, StringComparison.OrdinalIgnoreCase))).ToList();
            chosen = o.SheetMode switch
            {
                "all" => candidates,
                // the most used rows; OrderByDescending is stable, so on a tie the first sheet in workbook order wins (MRS)
                "most-rows" => candidates.OrderByDescending(g => g.LastRow).Take(1).ToList(),
                _ => (o.SheetPrefer.Count > 0 && candidates.FirstOrDefault(g => o.SheetPrefer.Any(w => w.Length > 0 && g.Name.Contains(w, StringComparison.OrdinalIgnoreCase))) is { } preferred ? new List<IGrid> { preferred } : candidates.Take(1).ToList()),
            };
        }

        var dataRows = 0;
        var rows = new List<Row>();
        var sheets = new List<Sheet>();
        var skipped = new List<string>();
        foreach (var grid in chosen)
        {
            var lastRow = grid.LastRow;
            var lastCol = grid.LastCol;
            // a sheet with no used column, or a header but fewer than two used rows, has no data (Equipment, MDR)
            if (lastCol == 0 || lastRow == 0 || (o.Detect is not null || o.HeaderRow > 0) && lastRow < 2) { skipped.Add(grid.Name); continue; }

            var headerRow = o.Detect is { } detect ? DetectHeader(grid, detect, Math.Min(lastRow, detect.Scan), lastCol) : Math.Max(o.HeaderRow, 0);
            if (headerRow > 0 && headerRow >= lastRow) { skipped.Add(grid.Name); continue; }
            if (o.Detect is not null && headerRow == 0)
            {
                if (o.SkipMissingSheet) { skipped.Add(grid.Name); continue; }
                return Refuse(RefusedHeaderMissing, Msg($"No header row was found in the sheet '{grid.Name}'.", $"ردیف عنوان در شیت «{grid.Name}» پیدا نشد."));
            }

            // header text (normalised) to column number; on a repeated header the first column wins (Equipment)
            var headerMap = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            var headerTexts = new string[lastCol + 1];
            var effective = new string[lastCol + 1];   // the normalised header of each column; with fillBlank a blank one is the header to its left
            Array.Fill(effective, "");
            if (headerRow > 0)
                for (var c = 1; c <= lastCol; c++)
                {
                    headerTexts[c] = grid.Text(headerRow, c);
                    var h = NormaliseHeader(headerTexts[c]);
                    if (h.Length == 0 && o.FillBlankHeaders && c > 1) h = effective[c - 1];
                    effective[c] = h;
                    if (h.Length > 0) { if (!headerMap.TryGetValue(h, out var list)) headerMap[h] = list = []; list.Add(c); }
                }

            var columnsOf = o.Columns.ToDictionary(col => col.Field, col => Resolve(col, headerMap, lastCol, o.RepeatedLast), StringComparer.Ordinal);
            // the repeated blocks of this sheet (E1-a): the normalised header of each column, and where each group's blocks are
            var normalised = Enumerable.Range(0, lastCol + 1).Select(c => c == 0 || headerRow == 0 ? "" : effective[c]).ToList();
            var blocksOf = o.Groups.ToDictionary(g => g.Name, g => StagedImportGroups.Blocks(g, normalised, lastCol), StringComparer.Ordinal);
            var missing = o.RequiredHeaders.Where(f => !columnsOf.TryGetValue(f, out var cols) || cols.Count == 0).ToList();
            if (missing.Count > 0)
            {
                if (o.SkipMissingSheet) { skipped.Add(grid.Name); continue; }
                var list = string.Join(", ", missing);
                return Refuse(RefusedHeaderMissing, Msg($"The sheet '{grid.Name}' is missing the columns: {list}.", $"ستون‌های زیر در شیت «{grid.Name}» نیستند: {list}."));
            }

            var used = columnsOf.Values.SelectMany(c => c).ToHashSet();
            var unrecognised = new List<string>();
            if (headerRow > 0)
                for (var c = 1; c <= lastCol; c++)
                    if (headerTexts[c].Length > 0 && !used.Contains(c)) unrecognised.Add(headerTexts[c]);
            sheets.Add(new Sheet(grid.Name, headerRow, unrecognised, headerRow > 0 ? headerTexts.Skip(1).Select(h => h ?? "").ToList() : null));

            dataRows += lastRow - headerRow;
            if (dataRows > o.MaxRows)
                return Refuse(RefusedMaxRows, Msg($"The file exceeds the maximum of {o.MaxRows} rows.", $"تعداد ردیف‌های فایل از سقف {o.MaxRows} بیشتر است."));

            for (var r = headerRow + 1; r <= lastRow; r++)
            {
                var cells = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var any = false;
                for (var c = 1; c <= lastCol; c++)
                {
                    var text = grid.Text(r, c);
                    if (text.Length > 0) any = true;
                    cells[c.ToString(CultureInfo.InvariantCulture)] = text;
                    if (headerRow > 0 && headerTexts[c].Length > 0) cells[headerTexts[c]] = text;
                }
                if (!any) continue;

                var values = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var (field, cols) in columnsOf)
                {
                    var value = "";
                    // the first source with a value wins (Equipment GetByHeader)
                    foreach (var c in cols)
                    {
                        value = o.DateFields.Contains(field) ? DateText(grid, r, c) : grid.Text(r, c);
                        if (value.Length > 0) break;
                    }
                    values[field] = value;
                }
                if (o.SheetField is { Length: > 0 } sheetField) values[sheetField] = grid.Name;
                // a group's lead column is the one just before its first block (the plan date that sits in front of the first revision), read as a field of the row
                foreach (var g in o.Groups)
                    if (g.Lead is { Length: > 0 } lead && blocksOf[g.Name] is { Count: > 0 } leadBlocks && leadBlocks[0].Start > 1)
                        values[lead] = o.DateFields.Contains(lead) ? DateText(grid, r, leadBlocks[0].Start - 1) : grid.Text(r, leadBlocks[0].Start - 1);
                if (o.SkipRowWhenBlank is { } key && values.GetValueOrDefault(key) is null or "") continue;
                if (o.SkipRowWhenAllBlank.Count > 0 && o.SkipRowWhenAllBlank.All(blankField => string.IsNullOrWhiteSpace(values.GetValueOrDefault(blankField)))) continue;

                Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, string>>>? groupRows = null;
                if (o.Groups.Count > 0)
                {
                    groupRows = new(StringComparer.Ordinal);
                    foreach (var g in o.Groups)
                        groupRows[g.Name] = StagedImportGroups.Extract(g, blocksOf[g.Name], normalised, c => grid.Text(r, c), c => TryDate(grid, r, c));
                }

                rows.Add(new Row(grid.Name, grid.RowNumber(r), values, cells, groupRows));
            }
        }
        return new Result(rows, sheets, skipped, null, null);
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
        public string Text(int row, int col) => sheet.Cell(row, col).GetString().Trim();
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
