using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.AI.Parser;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// SCRUM-1376: a table of a PDF read without AI (PdfTableReader finds the lines and cells), by the words of the definition:
//   "table": { "list": "items",                                                     the list of the input answer its lines are rows of
//     "heading": { "words": ["code", "note"], "least": 2, "counting": ["no"] },     how the heading is known; counting: headings of a column that only counts the lines
//     "columns": { "code": "code|number", "note": "note" },                         the field of a column: the first whose pattern its heading holds; any other cell goes to rest of the list
//     "anchor": "code",                                                             a line without it belongs to the nearest line that has it
//     "flags": { "spare": "SPARE" },                                                true when a cell holds the word
//     "moves": [ { "from": ["note"], "pattern": "\\d+ kg", "to": "weight" } ],      parts that stand in the wrong column
//     "overlap": { "code": "note" },                                                words at the end of the first that begin the second are taken off the first
//     "about": { "number": ["Doc. No.:"] } }                                        a field about the file: the word after one of these marks on a page
public static class FileTable
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(1);

    public static FileReading Read(string path, string ending, JsonObject table, FileAnswer answer)
    {
        if (!ending.Equals(".pdf", StringComparison.OrdinalIgnoreCase)) return FileReading.Failed($"A table is read without AI only from a PDF (this file: {ending}).", $"استخراج بدون AI فقط برای PDF پشتیبانی می‌شود (فایل فعلی: {ending}).");
        var heading = table["heading"]!;
        var found = PdfTableReader.Read(path, new PdfTableHeading(EntityJson.Names(heading["words"]), (int)heading["least"]!, EntityJson.Names(heading["counting"])));
        var list = answer.List(EntityJson.Str(table["list"]))!;
        return new FileReading(true)
        {
            Pieces = found.Pages.Count,
            Understood = found.Tables.Count,
            About = found.Pages.Select(page => About(page, table["about"] as JsonObject ?? [], answer)).FirstOrDefault(a => a.Values.Any(v => v is not null)),
            Lists = new() { [list.Name] = found.Tables.SelectMany(lines => Rows(lines, table, list)).ToList() },
            Warnings = found.Tables.Count > 0 ? [] : [FileReading.Say("No page has a table with a known heading.", "هیچ صفحه‌ای جدولی با سرستون شناخته‌شده ندارد.")],
        };
    }

    /// <summary>The lines of one page as rows of the list. Pure.</summary>
    public static List<Dictionary<string, object?>> Rows(IReadOnlyList<PdfTableLine> lines, JsonObject table, FileList list)
    {
        var anchor = EntityJson.Str(table["anchor"]);
        var found = lines.Select(l => new Line(l, table, list)).ToList();
        var rows = found.Where(l => anchor is null || l.Row[anchor] is not null).ToList();
        if (rows.Count == 0) rows = found;
        foreach (var part in found.Except(rows).ToList()) rows.MinBy(r => Math.Abs(r.Y - part.Y))!.Take(part);
        foreach (var row in rows)
        {
            foreach (var move in (table["moves"] as JsonArray ?? []).OfType<JsonObject>()) Move(row.Row, EntityJson.Names(move["from"]), EntityJson.Str(move["pattern"])!, EntityJson.Str(move["to"])!);
            foreach (var (field, next) in table["overlap"] as JsonObject ?? []) TakeOff(row.Row, field, EntityJson.Str(next)!);
            list.SetRest(row.Row, row.Rest);
        }
        return rows.Select(r => r.Row).ToList();
    }

    private sealed class Line
    {
        public Line(PdfTableLine line, JsonObject table, FileList list)
        {
            (Y, Row) = (line.Y, list.Blank());
            foreach (var (heading, text) in line.Cells)
            {
                var field = (table["columns"] as JsonObject ?? []).FirstOrDefault(c => Regex.IsMatch(heading, EntityJson.Str(c.Value)!, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, Limit)).Key;
                if (field is not null && Row[field] is null) Row[field] = text;
                else Keep(field ?? heading, text);
            }
            foreach (var (field, word) in table["flags"] as JsonObject ?? [])
                if (line.Cells.Values.Any(v => v.Contains(EntityJson.Str(word)!, StringComparison.OrdinalIgnoreCase))) Row[field] = true;
        }

        public double Y { get; }
        public Dictionary<string, object?> Row { get; }
        public Dictionary<string, string> Rest { get; } = new(StringComparer.Ordinal);

        /// <summary>Adds what another line says to this one; a text that has a value already gets both.</summary>
        public void Take(Line other)
        {
            foreach (var (field, value) in other.Row) if (value is not null) Row[field] = value is string text && Row[field] is string own ? $"{own}; {text}" : value;
            foreach (var (name, text) in other.Rest) Keep(name, text);
        }

        private void Keep(string name, string text)
        {
            var key = name;
            for (var n = 2; Rest.ContainsKey(key); n++) key = $"{name} ({n})";
            Rest[key] = text;
        }
    }

    private static void Move(Dictionary<string, object?> row, IReadOnlyList<string> from, string pattern, string to)
    {
        var moved = new List<string>();
        foreach (var field in from)
        {
            if (row[field] is not string text || Regex.Matches(text, pattern, RegexOptions.None, Limit) is not { Count: > 0 } parts) continue;
            moved.AddRange(parts.Select(p => p.Value.Replace(" ", "")));
            var left = Regex.Replace(Regex.Replace(text, pattern, "", RegexOptions.None, Limit), @"[\s;]{2,}", "; ").Trim(' ', ';');
            row[field] = left.Length > 0 ? left : null;
        }
        if (moved.Count > 0) row[to] = string.Join(", ", row[to] is string own ? moved.Prepend(own) : moved);
    }

    private static void TakeOff(Dictionary<string, object?> row, string field, string next)
    {
        while (row[field] is string text && row[next] is string following && text.LastIndexOf(' ') is var space && space > 0 && following.StartsWith(text[(space + 1)..], StringComparison.OrdinalIgnoreCase))
            row[field] = text[..space].TrimEnd();
    }

    private static Dictionary<string, object?> About(string page, JsonObject marks, FileAnswer answer)
    {
        var about = answer.AboutFields.ToDictionary(f => f.Key, _ => (object?)null, StringComparer.Ordinal);
        foreach (var (field, words) in marks) about[field] = EntityJson.Names(words).Select(mark => After(page, mark)).FirstOrDefault(v => v is not null);
        return about;
    }

    /// <summary>The word after a mark in a text.</summary>
    private static string? After(string text, string mark)
    {
        var at = text.IndexOf(mark, StringComparison.OrdinalIgnoreCase);
        return at >= 0 && text[(at + mark.Length)..].TrimStart().Split(' ')[0] is { Length: > 0 } word ? word : null;
    }
}
