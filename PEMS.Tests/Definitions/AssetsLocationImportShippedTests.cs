using System.Text.Json.Nodes;
using ClosedXML.Excel;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using C = PEMS.Web.Definitions.StagedImportClassifier;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250: the functional location workbook import of the model <c>assets.functional-location</c>, run over the shipped profile without a database: the header, a cell with several
/// codes split under a parent row of the area name, and the statuses New / Existing / Conflict / Invalid against the table and the file.
/// </summary>
public sealed class AssetsLocationImportShippedTests
{
    private static JsonObject Profile() => (JsonObject)ShippedDefinitions.Payload("action", "fl-import-stage")["parameters"]!;

    private static readonly RecordModel Location = ModelRecords.Parse("assets", "functional-location", ShippedDefinitions.Payload("model", "assets.functional-location").ToJsonString());

    [Fact]
    public void The_first_sheet_is_read_by_the_header_row_its_two_words_find()
    {
        using var wb = new XLWorkbook();
        var sheet = wb.Worksheets.Add("Areas");
        sheet.Cell(1, 1).Value = "Plant areas";
        sheet.Cell(2, 1).Value = "No"; sheet.Cell(2, 2).Value = "AREA NAME"; sheet.Cell(2, 3).Value = "AREA CODE";
        sheet.Cell(3, 1).Value = "1"; sheet.Cell(3, 2).Value = "FINISHING"; sheet.Cell(3, 3).Value = "85A07, 85A08";
        var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;

        var result = StagedImportReader.Read(ms, ".xlsx", StagedImportReader.Options.From(Profile(), []));

        Assert.False(result.Refused);
        var row = Assert.Single(result.Rows).Values;
        Assert.Equal("FINISHING", row["name"]);
        Assert.Equal("FINISHING", row["area"]);
        Assert.Equal("85A07, 85A08", row["code"]);
    }

    private static C.SourceRow Row(int n, string name, string code)
        => new("Areas", n, new Dictionary<string, string?> { ["name"] = name, ["area"] = name, ["code"] = code });

    private static C.Data Held(params (int Id, string Code, string Name)[] rows)
    {
        var profile = Profile();
        return new C.Data(Existing: rows.Select(r => new Dictionary<string, object?> { ["code"] = r.Code, ["name"] = r.Name, ["area"] = r.Name })
            .Select((values, i) => (Key: C.IdentityKeyOf(profile, values), Row: new C.ExistingTarget(rows[i].Id, values))).ToDictionary(x => x.Key, x => x.Row, StringComparer.Ordinal));
    }

    [Fact]
    public void A_cell_with_several_codes_gives_a_parent_row_of_the_area_name_and_a_row_per_code_under_it()
    {
        var rows = C.Classify(Location, Profile(), [Row(3, "FINISHING", "85A07, 85A08; 85a07 / 85A10"), Row(4, "UTILITY", "90U01")], Held()).Rows;

        Assert.Equal(5, rows.Count);
        Assert.True(rows[0].IsSplitParent);
        Assert.Equal("FINISHING", rows[0].Values["code"]);
        Assert.Equal("FINISHING", rows[0].Values["name"]);
        Assert.Equal(["85A07", "85A08", "85A10"], rows.Skip(1).Take(3).Select(r => (string?)r.Values["code"]));
        Assert.All(rows.Skip(1).Take(3), r => { Assert.Equal("FINISHING", r.ParentKey); Assert.Equal("FINISHING", r.Values["name"]); Assert.Equal("FINISHING", r.Values["area"]); });
        Assert.Null(rows[4].ParentKey);   // one code: no parent row
        Assert.All(rows, r => { Assert.Equal("New", r.Status); Assert.Equal("Create", r.Action); Assert.True(r.Include); });
    }

    [Fact]
    public void A_code_is_Existing_Conflict_or_Invalid_against_the_table_and_the_file_and_only_New_rows_are_included()
    {
        var file = new[]
        {
            Row(3, "Finishing ", "85A07"),      // held with the same name
            Row(4, "PACKING", "85A08"),         // held with another name
            Row(5, "UTILITY", "90U01"),
            Row(6, "utility", "90u01"),         // the same code and name again in the file
            Row(7, "OFFSITE", "90U01"),         // the same code claimed by another name
            Row(8, "NO CODE", ""),
            Row(9, "", "70X01"),
        };

        var rows = C.Classify(Location, Profile(), file, Held((1, "85A07", "FINISHING"), (2, "85A08", "FINISHING"))).Rows;

        Assert.Equal(["Existing", "Conflict", "New", "Conflict", "Conflict", "Invalid", "Invalid"], rows.Select(r => r.Status));
        Assert.Equal(["Skip", "Conflict", "Create", "Conflict", "Conflict", "Reject", "Reject"], rows.Select(r => r.Action));
        Assert.Equal([false, false, true, false, false, false, false], rows.Select(r => r.Include));
        Assert.Equal(C.Levels.Warning, rows[3].Level);
        Assert.Equal(C.Levels.Error, rows[4].Level);     // a contradiction of the source
        Assert.Equal(1, rows[0].TargetRecordId);
    }
}
