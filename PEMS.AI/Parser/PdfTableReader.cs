using UglyToad.PdfPig;

namespace PEMS.Application.AI.Parser;

/// <summary>A word of a page and where it stands.</summary>
public sealed record PdfPiece(string Text, double Left, double Right, double Bottom);

/// <summary>A line of a table: its height on the page and its cells by the heading of the column.</summary>
public sealed record PdfTableLine(double Y, IReadOnlyDictionary<string, string> Cells);

/// <summary>How a table is known: the words of its heading, how many of them a line of the heading has, and the headings of a column that only counts the
/// lines.</summary>
public sealed record PdfTableHeading(IReadOnlyCollection<string> Words, int Least, IReadOnlyCollection<string> Counting);

/// <summary>What a PDF holds: the text of every page, and the lines of every page with a table.</summary>
public sealed record PdfTables(IReadOnlyList<string> Pages, IReadOnlyList<IReadOnlyList<PdfTableLine>> Tables);

/// <summary>
/// Reads the tables of a PDF that holds text (not a scan) from the places of its words, without AI. A page without the heading (a cover, an index) has no
/// table. The heading may take several lines: each is split into columns of its own, and columns of different lines are one when they stand above each
/// other. What the columns mean is not known here.
/// </summary>
public static class PdfTableReader
{
    private const double SameLine = 3;
    private const double SameColumn = 15;
    private const int HeadingWithin = 30;

    private sealed record Column(string Label, double Left, double Right)
    {
        public double Center => (Left + Right) / 2;
    }

    public static PdfTables Read(string path, PdfTableHeading heading)
    {
        using var document = PdfDocument.Open(path);
        var pages = document.GetPages().Select(p => p.GetWords()
            .Select(w => new PdfPiece(w.Text, w.BoundingBox.Left, w.BoundingBox.Right, w.BoundingBox.Bottom)).ToList()).ToList();
        return new PdfTables(
            pages.Select(p => string.Join(" ", p.OrderByDescending(w => w.Bottom).ThenBy(w => w.Left).Select(w => w.Text))).ToList(),
            pages.Select(p => Table(p, heading)).OfType<IReadOnlyList<PdfTableLine>>().ToList());
    }

    /// <summary>The lines below the heading of a page, or null for a page without it. Pure.</summary>
    public static IReadOnlyList<PdfTableLine>? Table(IReadOnlyList<PdfPiece> words, PdfTableHeading heading)
    {
        var lines = Lines(words);
        var (first, last) = HeadingLines(lines, heading);
        if (first < 0) return null;
        var columns = Columns(lines.GetRange(first, last - first + 1), heading.Counting);
        return lines.Skip(last + 1).Select(line => new PdfTableLine(line[0].Bottom, Cells(line, columns))).ToList();
    }

    private static List<List<PdfPiece>> Lines(IReadOnlyList<PdfPiece> words)
    {
        var lines = new List<List<PdfPiece>>();
        foreach (var word in words.OrderByDescending(w => w.Bottom))
        {
            var line = lines.FirstOrDefault(l => Math.Abs(l[0].Bottom - word.Bottom) < SameLine);
            if (line is null) lines.Add(line = []);
            line.Add(word);
        }
        return lines.Select(l => l.OrderBy(w => w.Left).ToList()).ToList();
    }

    /// <summary>The first and the last line of the heading; one line in between may lack its words.</summary>
    private static (int First, int Last) HeadingLines(List<List<PdfPiece>> lines, PdfTableHeading heading)
    {
        var (first, last) = (-1, -1);
        for (var i = 0; i < Math.Min(lines.Count, HeadingWithin); i++)
        {
            if (lines[i].Count(w => heading.Words.Contains(w.Text.Trim('.', ':', ','), StringComparer.OrdinalIgnoreCase)) >= heading.Least)
                (first, last) = (first < 0 ? i : first, i);
            else if (first >= 0 && i > last + 1) break;
        }
        return (first, last);
    }

    private static List<Column> Columns(List<List<PdfPiece>> heading, IReadOnlyCollection<string> counting)
    {
        var groups = new List<List<(Column Column, int Line)>>();
        foreach (var one in heading.SelectMany((line, i) => ColumnsOfLine(line, counting).Select(c => (Column: c, Line: i))))
        {
            var above = groups.Where(g => g.Any(o => o.Line != one.Line && o.Column.Left <= one.Column.Right && one.Column.Left <= o.Column.Right)).ToList();
            groups.RemoveAll(above.Contains);
            groups.Add([.. above.SelectMany(g => g), one]);
        }
        var columns = groups.Select(g => new Column(string.Join(" ", g.OrderBy(o => o.Line).ThenBy(o => o.Column.Left).Select(o => o.Column.Label)),
            g.Min(o => o.Column.Left), g.Max(o => o.Column.Right)))
            .OrderBy(c => c.Left).ToList();
        // a column ends halfway to the next one: the raw end of a long heading reaches into its neighbour
        for (var i = 0; i < columns.Count - 1; i++)
        {
            var middle = (columns[i].Right + columns[i + 1].Left) / 2;
            (columns[i], columns[i + 1]) = (columns[i] with { Right = middle }, columns[i + 1] with { Left = middle });
        }
        return Told(columns);
    }

    /// <summary>The columns of one line of the heading: words that stand close are one, but a leading heading that only counts the lines stays alone.</summary>
    private static List<Column> ColumnsOfLine(List<PdfPiece> line, IReadOnlyCollection<string> counting)
    {
        var columns = new List<Column>();
        foreach (var word in line)
        {
            var alone = columns.Count == 1 && counting.Contains(columns[0].Label.Trim(), StringComparer.OrdinalIgnoreCase);
            if (columns.Count > 0 && !alone && word.Left <= columns[^1].Right + SameColumn)
                columns[^1] = new Column(columns[^1].Label + " " + word.Text, columns[^1].Left, Math.Max(columns[^1].Right, word.Right));
            else columns.Add(new Column(word.Text, word.Left, word.Right));
        }
        return columns;
    }

    /// <summary>Columns with the same heading are told apart by a number, so no cell takes the place of another.</summary>
    private static List<Column> Told(List<Column> columns)
        => columns.Select((c, i) =>
        {
            var before = columns.Take(i).Count(o => string.Equals(o.Label, c.Label, StringComparison.OrdinalIgnoreCase));
            return before == 0 ? c : c with { Label = $"{c.Label} ({before + 1})" };
        }).ToList();

    /// <summary>The words of a line by column: the narrowest column that holds the middle of the word, else the nearest.</summary>
    private static Dictionary<string, string> Cells(List<PdfPiece> line, List<Column> columns)
        => line.GroupBy(word =>
        {
            var middle = (word.Left + word.Right) / 2;
            return columns.Where(c => middle >= c.Left && middle <= c.Right).MinBy(c => c.Right - c.Left) ?? columns.MinBy(c => Math.Abs(c.Center - middle))!;
        }).ToDictionary(g => g.Key.Label, g => string.Join(" ", g.Select(w => w.Text)));
}
