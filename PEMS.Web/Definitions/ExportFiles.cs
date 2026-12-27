using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace PEMS.Web.Definitions;

/// <summary>A CSV file or a workbook written page by page into a file on disk while the rows are read, so an export holds one page in memory and has no most of
/// its own.</summary>
public static class ExportFiles
{
    /// <summary>The rows of one worksheet, without its header (a limit of the workbook format).</summary>
    public const int SheetRows = 1_048_575;
    private const int CellText = 32_767, FittedRows = 200;
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main",
        Relations = "http://schemas.openxmlformats.org/officeDocument/2006/relationships", Package = "http://schemas.openxmlformats.org/package/2006/";

    /// <summary>An empty file in the folder for temporary files, deleted when it is closed (the answer closes it).</summary>
    public static Stream Temporary()
        => new FileStream(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1 << 16,
            FileOptions.DeleteOnClose | FileOptions.Asynchronous);

    /// <summary>UTF-8 with a byte order mark, so Excel reads Persian text; every cell quoted, and a cell that would run as a formula written as text.</summary>
    public static async Task CsvAsync(Stream to, IReadOnlyList<string> headers, IAsyncEnumerable<List<IReadOnlyList<string>>> pages)
    {
        static string Line(IEnumerable<string> cells)
            => string.Join(',', cells.Select(cell => "\"" + FileExportAction.Safe(cell).Replace("\"", "\"\"") + "\"")) + "\r\n";
        await using var text = new StreamWriter(to, new UTF8Encoding(true), leaveOpen: true);
        await text.WriteAsync(Line(headers));
        await foreach (var page in pages)
            foreach (var row in page) await text.WriteAsync(Line(row));
    }

    /// <summary>A workbook of text cells (nothing in a cell is evaluated): bold headers in a frozen row, the sheet right to left for a right-to-left language,
    /// the columns as wide as the first rows (6 to 60 characters, longer text wraps).</summary>
    public static async Task XlsxAsync(Stream to, IReadOnlyList<string> headers, IAsyncEnumerable<List<IReadOnlyList<string>>> pages, bool rtl)
    {
        using var zip = new ZipArchive(to, ZipArchiveMode.Create, leaveOpen: true);
        void Part(string name, string xml)
        {
            using var part = new StreamWriter(zip.CreateEntry(name).Open());
            part.Write("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" + xml);
        }
        const string kind = "application/vnd.openxmlformats-officedocument.spreadsheetml.";
        Part("[Content_Types].xml", $"<Types xmlns=\"{Package}content-types\"><Default Extension=\"rels\" "
            + "ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/>"
            + $"<Override PartName=\"/xl/workbook.xml\" ContentType=\"{kind}sheet.main+xml\"/><Override PartName=\"/xl/styles.xml\" "
                + $"ContentType=\"{kind}styles+xml\"/><Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"{kind}worksheet+xml\"/></Types>");
        Part("_rels/.rels", $"<Relationships xmlns=\"{Package}relationships\"><Relationship Id=\"rId1\" Type=\"{Relations}/officeDocument\" "
            + "Target=\"xl/workbook.xml\"/></Relationships>");
        Part("xl/workbook.xml", $"<workbook xmlns=\"{Main}\" xmlns:r=\"{Relations}\"><sheets><sheet name=\"Export\" sheetId=\"1\" "
            + "r:id=\"rId1\"/></sheets></workbook>");
        Part("xl/_rels/workbook.xml.rels",
            $"<Relationships xmlns=\"{Package}relationships\"><Relationship Id=\"rId1\" Type=\"{Relations}/worksheet\" Target=\"worksheets/sheet1.xml\"/>"
            + $"<Relationship Id=\"rId2\" Type=\"{Relations}/styles\" Target=\"styles.xml\"/></Relationships>");
        // the looks of a cell: 0 as it is, 1 wrapped, 2 bold and wrapped
        const string wrapped = "applyAlignment=\"1\"><alignment wrapText=\"1\"/></xf>", font = "<sz val=\"11\"/><name val=\"Calibri\"/></font>";
        Part("xl/styles.xml", $"<styleSheet xmlns=\"{Main}\"><fonts count=\"2\"><font>{font}<font><b/>{font}</fonts><fills count=\"2\"><fill><patternFill "
            + "patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills>"
            + "<borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders><cellStyleXfs count=\"1\"><xf numFmtId=\"0\" "
                + "fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>"
            + $"<cellXfs count=\"3\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" "
                + $"borderId=\"0\" xfId=\"0\" {wrapped}"
            + $"<xf numFmtId=\"0\" fontId=\"1\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\" {wrapped}</cellXfs></styleSheet>");
        await SheetAsync(zip.CreateEntry("xl/worksheets/sheet1.xml"), headers, pages, rtl);
    }

    private static async Task SheetAsync(ZipArchiveEntry entry, IReadOnlyList<string> headers, IAsyncEnumerable<List<IReadOnlyList<string>>> pages, bool rtl)
    {
        await using var part = entry.Open();
        using var xml = XmlWriter.Create(part, new XmlWriterSettings { Encoding = new UTF8Encoding(false) });
        var columns = headers.Select((_, i) => Column(i)).ToList();
        var number = 0;
        void Row(IReadOnlyList<string> cells, string look)
        {
            var at = (++number).ToString(CultureInfo.InvariantCulture);
            xml.WriteStartElement("row", Main); xml.WriteAttributeString("r", at);
            for (var c = 0; c < cells.Count; c++)
            {
                xml.WriteStartElement("c", Main); xml.WriteAttributeString("r", columns[c] + at); xml.WriteAttributeString("s", look);
                    xml.WriteAttributeString("t", "inlineStr");
                xml.WriteStartElement("is", Main); xml.WriteStartElement("t", Main); xml.WriteAttributeString("xml", "space", null, "preserve");
                xml.WriteString(Plain(cells[c]));
                xml.WriteEndElement(); xml.WriteEndElement(); xml.WriteEndElement();
            }
            xml.WriteEndElement();
        }

        xml.WriteStartElement("worksheet", Main);
        var started = false;
        void Start(IReadOnlyList<IReadOnlyList<string>> first)
        {
            started = true;
            var widths = headers.Select((h, i) => first.Take(FittedRows).Select(r => r[i].Length).Append(h.Length).Max())
                .Select((w, i) => $"<col min=\"{i + 1}\" max=\"{i + 1}\" width=\"{Math.Clamp(w + 2, 6, 60)}\" customWidth=\"1\"/>");
            xml.WriteRaw($"<sheetViews><sheetView rightToLeft=\"{(rtl ? 1 : 0)}\" workbookViewId=\"0\"><pane ySplit=\"1\" topLeftCell=\"A2\" "
                + $"activePane=\"bottomLeft\" state=\"frozen\"/></sheetView></sheetViews><cols>{string.Concat(widths)}</cols>");
            xml.WriteStartElement("sheetData", Main);
            Row(headers, "2");
        }
        await foreach (var page in pages)
        {
            if (!started) Start(page);
            foreach (var row in page) Row(row, "1");
        }
        if (!started) Start([]);
        xml.WriteEndElement(); xml.WriteEndElement();
    }

    /// <summary>The letters of a column: A, B, ... Z, AA.</summary>
    private static string Column(int index) => (index >= 26 ? Column(index / 26 - 1) : "") + (char)('A' + index % 26);

    // a character XML does not know is left out; a text longer than a cell may hold ends with a mark
    private static string Plain(string text)
    {
        if (!text.All(ch => XmlConvert.IsXmlChar(ch) || char.IsSurrogate(ch)))
            text = string.Concat(text.Where(ch => XmlConvert.IsXmlChar(ch) || char.IsSurrogate(ch)));
        return text.Length <= CellText ? text : text[..(CellText - 1)] + "…";
    }
}
