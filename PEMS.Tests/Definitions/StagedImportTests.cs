using System.Text;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using PEMS.Web.Definitions;
using Xunit;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1197 &amp; SCRUM-1196: unit tests for the generic staged import parser, normalizers, identity keys and definition validation.</summary>
public sealed class StagedImportTests
{
    [Fact]
    public void Csv_parser_handles_quoted_commas_escaped_quotes_and_headers()
    {
        var csv = "Discipline,EquipmentGroupCode,EquipmentGroupName,CompanyName,Origin\r\n" +
                  "Mechanical,ME-01,\"Pumps, Centrifugal\",\"Sulzer \"\"AG\"\"\",Switzerland\r\n" +
                  "Electrical,EL-02,Switchgear,Siemens,Germany\r\n";
        using var ms = new MemoryStream(Encoding.UTF8.GetBytes(csv));
        var rows = StagedImportParser.Read(ms, ".csv", skipRows: 1, maxRows: 100);

        Assert.Equal(2, rows.Count);
        Assert.Equal(2, rows[0].RowNumber);
        Assert.Equal("Pumps, Centrifugal", rows[0].Cells["EquipmentGroupName"]);
        Assert.Equal("Sulzer \"AG\"", rows[0].Cells["CompanyName"]);
        Assert.Equal("Switzerland", rows[0].Cells["Origin"]);
        Assert.Equal("Siemens", rows[1].Cells["CompanyName"]);
    }

    [Fact]
    public void Xlsx_parser_reads_header_mapped_rows_and_enforces_max_rows()
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("AVL");
        ws.Cell(1, 1).Value = "Discipline";
        ws.Cell(1, 2).Value = "CompanyName";
        ws.Cell(2, 1).Value = "Instrumentation";
        ws.Cell(2, 2).Value = "Yokogawa";
        ws.Cell(3, 1).Value = "Mechanical";
        ws.Cell(3, 2).Value = "Flowserve";
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;

        var rows = StagedImportParser.Read(ms, ".xlsx", skipRows: 1, maxRows: 10);
        Assert.Equal(2, rows.Count);
        Assert.Equal("Yokogawa", rows[0].Cells["CompanyName"]);
        Assert.Equal("Flowserve", rows[1].Cells["CompanyName"]);

        ms.Position = 0;
        Assert.Throws<InvalidOperationException>(() => StagedImportParser.Read(ms, ".xlsx", skipRows: 1, maxRows: 1));
    }

    [Fact]
    public void Normalizer_and_identity_key_are_deterministic_and_case_insensitive()
    {
        Assert.Equal("ME-01 PUMP", StagedImportParser.Normalize("  me-01   pump  ", "upper,collapse-spaces"));
        var rowA = new Dictionary<string, object?> { ["discipline"] = "Mechanical", ["companyName"] = "  Sulzer   AG ", ["origin"] = "Switzerland" };
        var rowB = new Dictionary<string, object?> { ["discipline"] = "mechanical", ["companyName"] = "sulzer ag", ["origin"] = "SWITZERLAND" };
        Assert.Equal(
            StagedImportParser.BuildIdentityKey(rowA, ["discipline", "companyName", "origin"]),
            StagedImportParser.BuildIdentityKey(rowB, ["discipline", "companyName", "origin"]));
    }

    [Fact]
    public void Shipped_avl_staged_import_actions_validate_cleanly()
    {
        var stage = new StagedImportStageAction(null!, null!);
        var commit = new StagedImportCommitAction(null!);
        var discard = new StagedImportDiscardAction(null!);

        JsonObject Params(string key) =>
            JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "definitions-system", "action", "core", key + ".json")))!["payload"]!["parameters"]!.AsObject();

        Assert.Empty(stage.ValidateParameters(Params("avl-import-stage")));
        Assert.Empty(commit.ValidateParameters(Params("avl-import-commit")));
        Assert.Empty(discard.ValidateParameters(Params("avl-import-discard")));
    }
}
