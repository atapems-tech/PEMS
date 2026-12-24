using System.Text.Json.Nodes;
using ClosedXML.Excel;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using C = PEMS.Web.Definitions.StagedImportClassifier;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1, assets): the functional location workbook import is the <c>import</c> section of the model <c>assets.functional-location</c> on the generic staged import.
/// Spec tests on the SHIPPED profile in place of the deleted import service and its tests: the header by its words, a code cell with several codes split under a parent row made from
/// the area name, the statuses New / Existing / Conflict / Invalid against the table and the file, and the old permissions. No database.
/// </summary>
public sealed class AssetsLocationImportShippedTests
{
    private static JsonObject Profile() => (JsonObject)ShippedDefinitions.Payload("action", "fl-import-stage")["parameters"]!;

    private static readonly RecordType Location = ModelRecords.Parse("assets", "functional-location", ShippedDefinitions.Payload("model", "assets.functional-location").ToJsonString());

    [Fact]
    public void The_shipped_profile_is_valid_and_its_actions_forms_and_batch_lists_exist()
    {
        Assert.Empty(new StagedImportStageAction(null!, null!).ValidateParameters(Profile()));
        foreach (var import in new[] { "fl-import", "equipment-import" })
        {
            foreach (var verb in new[] { "stage", "commit", "discard", "reject", "errors", "template", "row-include", "row-exclude" })
                Assert.True(ShippedDefinitions.Exists("action", import + "-" + verb), import + "-" + verb);
            foreach (var form in new[] { "upload", "commit", "discard", "reject" })
                Assert.True(ShippedDefinitions.Exists("form", import + "-" + form), import + "-" + form);
            var batches = ShippedDefinitions.Payload("data-source", import + "-batches");
            Assert.Equal("record", (string?)batches["provider"]);
            Assert.Empty(new RecordGridProvider(null!).ValidateParameters((JsonObject)batches["parameters"]!));
        }
        Assert.Equal("fl-import-stage", (string?)ShippedDefinitions.Payload("form", "fl-import-upload")["actionKey"]);
        Assert.False(ShippedDefinitions.Exists("page", "fl-import-review"));   // the review is the generic staged import review
    }

    [Fact]
    public void The_permissions_are_the_ones_the_operations_had()
    {
        var permissions = Profile()["permissions"]!;

        Assert.Equal("FunctionalLocationImport.Create", (string?)permissions["stage"]);
        Assert.Equal("FunctionalLocationImport.Approve", (string?)permissions["commit"]);
        Assert.Equal("FunctionalLocationImport.Delete", (string?)permissions["discard"]);
        Assert.Equal("FunctionalLocationImport.View", (string?)permissions["read"]);
    }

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

    [Fact]
    public void The_commit_writes_parents_first_and_links_a_child_by_the_parent_field()
    {
        var options = StagedImportCommit.Options.From(Profile());

        Assert.Equal("parent", options.ParentKey);
        Assert.NotNull(Location.Field(options.ParentKey!));
        Assert.Equal("code", (string?)Profile()["split"]!["field"]);   // a child whose parent row is not written finds the existing parent by this field
    }

    [Fact]
    public void The_import_service_its_operations_its_rows_and_its_two_tables_are_gone_from_the_code()
    {
        var web = typeof(EngineRegistrations).Assembly;
        var application = typeof(PEMS.Application.Common.PemsOperationAttribute).Assembly;

        Assert.Null(web.GetType("PEMS.Web.Functions.Assets.FunctionalLocationImportFunctions"));
        Assert.Null(web.GetType("PEMS.Web.Functions.Assets.FunctionalLocationImportService"));
        Assert.Null(application.GetType("PEMS.Application.Interfaces.IFunctionalLocationImportService"));
        Assert.Null(application.GetType("PEMS.Application.DTOs.FunctionalLocationImportBatchDto"));
        Assert.Null(typeof(PEMS.Domain.Entities.Equipment).Assembly.GetType("PEMS.Domain.Entities.FunctionalLocationImportBatch"));
        Assert.Null(typeof(PEMS.Persistence.Context.PEMSDbContext).GetProperty("FunctionalLocationImportRows"));
    }
}
