using System.Text.Json.Nodes;
using ClosedXML.Excel;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using Xunit;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2h): the staged import parts the MDR register import is built from, as spec tests on the SHIPPED definition (action mdr-import-stage of the model documents.item): the header
/// row found by its words, a blank header that takes the previous one, a block whose key column sits in the middle (midpoint bounds, nearest cell), the placeholder revisions that still bound
/// their neighbours, and the templates of the links. Pure: a workbook built in the test, no database.
/// </summary>
public sealed class StagedImportMdrTests
{
    private static JsonObject Profile() => (JsonObject)ShippedDefinitions.Payload("action", "mdr-import-stage")["parameters"]!;

    [Fact]
    public void The_shipped_mdr_profile_is_valid_and_its_actions_exist()
    {
        Assert.Empty(new StagedImportStageAction(null!, null!).ValidateParameters(Profile()));
        foreach (var verb in new[] { "commit", "discard", "reject", "errors", "template" })
            Assert.True(ShippedDefinitions.Exists("action", "mdr-import-" + verb));
    }

    // block layout (as the register has it): [Transmittal No, Transmittal Date, POI, Comment Sheet No, Comment Date, Doc. Rev., Comment Status, Reply Transmittal, Reply Date, Reply No, Reply Status]
    private static MemoryStream Book()
    {
        using var wb = new XLWorkbook();
        var docs = wb.Worksheets.Add("Docs Area One");
        docs.Cell(1, 1).Value = "register title row";
        string[] block = ["Transmittal No.", "Transmittal Date", "POI", "Comment Sheet No.", "Comment Date", "Doc. Rev.", "Comment Status", "Reply Transmittal", "Reply Date", "Reply No.", "Reply Status"];
        string[] head = ["No", "Document No.", "Discipline", .. block, .. block];
        head[3 + 11 + 4] = "";   // the "Comment Date" of the second block is blank under a merged header
        for (var c = 0; c < head.Length; c++) docs.Cell(3, c + 1).Value = head[c];
        docs.Cell(4, 2).Value = "D-1"; docs.Cell(4, 3).Value = "PM";
        docs.Cell(4, 4).Value = "TR-1"; docs.Cell(4, 5).Value = "2026-03-01"; docs.Cell(4, 6).Value = "ifr"; docs.Cell(4, 9).Value = "0"; docs.Cell(4, 10).Value = "co*";
        docs.Cell(4, 15).Value = "TR-2"; docs.Cell(4, 16).Value = "2026-04-01"; docs.Cell(4, 20).Value = "1"; docs.Cell(4, 21).Value = "AP";
        docs.Cell(5, 2).Value = "D-2"; docs.Cell(5, 9).Value = "W.F.C"; docs.Cell(5, 20).Value = "3";   // a placeholder revision: no block, but it still bounds the next one
        wb.Worksheets.Add("Report").Cell(1, 1).Value = "Document No.";
        wb.Worksheets.Add("Docs No Number").Cell(1, 1).Value = "Something else";
        var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;
        return ms;
    }

    [Fact]
    public void The_register_is_read_by_its_header_words_and_each_revision_block_around_its_key_column()
    {
        var result = StagedImportReader.Read(Book(), ".xlsx", StagedImportReader.Options.From(Profile(), []));

        Assert.False(result.Refused);
        Assert.Equal(["Docs Area One"], result.Sheets.Select(s => s.Name));   // the report sheet and the sheet without a document number are skipped
        Assert.Equal(2, result.Rows.Count);
        var first = result.Rows[0];
        Assert.Equal("D-1", first.Values["document-no"]);
        var blocks = first.Groups!["revisions"];
        Assert.Equal(2, blocks.Count);
        Assert.Equal("TR-1", blocks[0]["transmittal-no"]);
        Assert.Equal("0", blocks[0]["revision-no"]);
        Assert.Equal("IFR", blocks[0]["poi"]);
        Assert.Equal("CO", blocks[0]["comment-status"]);   // upper case, the trailing * dropped
        Assert.Equal("TR-2", blocks[1]["transmittal-no"]);
        Assert.Equal("1", blocks[1]["revision-no"]);
        Assert.Equal("AP", blocks[1]["comment-status"]);
        // the blank header of the second block takes the one before it, so its date column is read as the comment sheet's neighbour
        Assert.False(blocks[1].ContainsKey("comment-date"));

        var second = result.Rows[1];
        Assert.Equal("D-2", second.Values["document-no"]);
        var only = Assert.Single(second.Groups!["revisions"]);   // the placeholder W.F.C is dropped, the "3" of the second block stays
        Assert.Equal("3", only["revision-no"]);
    }

    [Fact]
    public void The_links_of_a_revision_name_models_the_engine_writes_and_their_fields()
    {
        var links = (JsonArray)Profile()["groups"]!["revisions"]!["links"]!;
        Assert.Equal(["documents.revision", "documents.import-step", "documents.import-step", "documents.import-step", "documents.transmittal", "documents.transmittal-item"],
            links.Select(l => (string)l!["model"]!));
        foreach (var link in links.Concat((JsonArray)Profile()["links"]!).OfType<JsonObject>())
        {
            var key = ((string)link["model"]!).Split('.');
            var model = ModelRecords.Parse(key[0], key[1], ShippedDefinitions.Payload("model", (string)link["model"]!));
            Assert.True(model.Adopt!.Write);
            Assert.All((JsonObject)link["values"]!, value => Assert.NotNull(RecordFields.Of(model, value.Key)));
        }
    }

    [Fact]
    public void Templates_take_the_first_alternative_with_a_value_and_join_only_the_parts_that_have_something_to_say()
    {
        object? Of(string name) => name switch { "a" => "", "b" => "B", "n" => 5, _ => null };
        Assert.Equal("B", StagedImportTemplates.Expand("{a|b}", Of));
        Assert.Equal("N/A", StagedImportTemplates.Expand("{a|c|'N/A'}", Of));
        Assert.Equal(5, StagedImportTemplates.Expand("{n}", Of));   // one token alone is its value as it is
        Assert.Equal("x B y", StagedImportTemplates.Expand("x {b} y", Of));
        Assert.Null(StagedImportTemplates.Text("Reply No: {c}", Of));   // every token empty: the part says nothing
        Assert.Equal("Sheet: B", StagedImportTemplates.Text("Sheet: {b}", Of));
    }
}
