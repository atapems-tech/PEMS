using System.Text.Json.Nodes;
using ClosedXML.Excel;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using C = PEMS.Web.Definitions.StagedImportClassifier;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1, assets): the equipment workbook import is the <c>import</c> section of the model <c>assets.equipment</c> on the generic staged import. Spec tests on the SHIPPED
/// profile in place of the deleted import service: the header found by its words on every sheet, the columns by their aliases, the key (project, tag, description or name), what a new row
/// takes, what an update keeps, and the repeat inside the file. No database.
/// </summary>
public sealed class AssetsEquipmentImportShippedTests
{
    private static JsonObject Profile() => (JsonObject)ShippedDefinitions.Payload("action", "equipment-import-stage")["parameters"]!;

    private static readonly RecordType Equipment = ModelRecords.Parse("assets", "equipment", ShippedDefinitions.Payload("model", "assets.equipment").ToJsonString());

    [Fact]
    public void The_shipped_profile_is_valid_and_its_actions_and_forms_exist()
    {
        Assert.Empty(new StagedImportStageAction(null!, null!).ValidateParameters(Profile()));
        foreach (var verb in new[] { "commit", "discard", "reject", "errors", "template", "row-include", "row-exclude" })
            Assert.True(ShippedDefinitions.Exists("action", "equipment-import-" + verb), verb);
        foreach (var form in new[] { "upload", "commit", "discard", "reject" })
            Assert.True(ShippedDefinitions.Exists("form", "equipment-import-" + form), form);
        Assert.Equal("equipment-import-stage", (string?)ShippedDefinitions.Payload("form", "equipment-import-upload")["actionKey"]);
        Assert.False(ShippedDefinitions.Exists("page", "equipment-import-review"));   // the review is the generic staged import review
    }

    [Fact]
    public void The_permissions_are_the_ones_the_operations_had()
    {
        var permissions = Profile()["permissions"]!;

        Assert.Equal("EquipmentImport.Create", (string?)permissions["stage"]);
        Assert.Equal("EquipmentImport.Approve", (string?)permissions["commit"]);
        Assert.Equal("EquipmentImport.Delete", (string?)permissions["discard"]);
        Assert.Equal("EquipmentImport.View", (string?)permissions["read"]);
    }

    private static MemoryStream Book()
    {
        using var wb = new XLWorkbook();
        var mech = wb.Worksheets.Add("Mechanical");
        mech.Cell(1, 1).Value = "Equipment list of the plant";   // the header is the second row
        string[] head = ["Tag No.", "Item Name", "EQ Type", "Disc.", "Area", "P&ID Number", "Vendor", "MR No.", "PO No"];
        for (var c = 0; c < head.Length; c++) mech.Cell(2, c + 1).Value = head[c];
        string[] one = [" P-101 ", "Feed pump", "Pump", "ME", "U1", "PID-7", "Acme", "MR-1", "PO-9"];
        for (var c = 0; c < one.Length; c++) mech.Cell(3, c + 1).Value = one[c];
        mech.Cell(4, 2).Value = "a row without a tag";
        var inst = wb.Worksheets.Add("Instrument");
        inst.Cell(1, 1).Value = "Tag"; inst.Cell(1, 2).Value = "Description"; inst.Cell(1, 3).Value = "Device Type";
        inst.Cell(2, 1).Value = "FT-200"; inst.Cell(2, 2).Value = "Flow transmitter"; inst.Cell(2, 3).Value = "Transmitter";
        wb.Worksheets.Add("Notes").Cell(1, 1).Value = "nothing to read here";
        var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;
        return ms;
    }

    [Fact]
    public void Every_sheet_is_read_by_the_header_row_its_words_find_and_a_row_without_a_tag_is_skipped()
    {
        var result = StagedImportReader.Read(Book(), ".xlsx", StagedImportReader.Options.From(Profile(), []));

        Assert.False(result.Refused);
        Assert.Equal(2, result.Rows.Count);
        var pump = result.Rows[0].Values;
        Assert.Equal("Feed pump", pump["name"]);
        Assert.Equal("Pump", pump["equipment-type"]);
        Assert.Equal("ME", pump["discipline"]);
        Assert.Equal("PID-7", pump["pid-number"]);
        Assert.Equal("Acme", pump["manufacturer"]);
        Assert.Equal("MR-1", pump["mr-number-raw"]);
        Assert.Equal("PO-9", pump["po-number-raw"]);
        Assert.Equal("", pump["description"]);
        var transmitter = result.Rows[1].Values;
        Assert.Equal("FT-200", transmitter["tag-number"]);
        Assert.Equal("Flow transmitter", transmitter["name"]);          // the description column is the name too, as the old import read it
        Assert.Equal("Flow transmitter", transmitter["description"]);
        Assert.Equal("Transmitter", transmitter["equipment-type"]);
    }

    private static C.SourceRow Row(int n, params (string Field, string? Text)[] values)
    {
        var all = Profile()["columns"]!.AsObject().ToDictionary(c => c.Key, _ => (string?)"", StringComparer.Ordinal);   // the reader gives every column of the profile, empty when the sheet has none
        foreach (var (field, text) in values) all[field] = text;
        return new C.SourceRow("Sheet1", n, all);
    }

    private static readonly C.LookupCandidate[] Disciplines = [new(3, "ME", "Mechanical"), new(4, "IN", "Instrument")];

    private static C.Data Data(params (int Id, Dictionary<string, object?> Values)[] held)
    {
        var profile = Profile();
        var existing = held.ToDictionary(h => C.IdentityKeyOf(profile, h.Values), h => new C.ExistingTarget(h.Id, h.Values), StringComparer.Ordinal);
        return new C.Data(new Dictionary<string, object?> { ["project"] = 5 }, new Dictionary<string, IReadOnlyList<C.LookupCandidate>> { ["discipline"] = Disciplines }, existing);
    }

    [Fact]
    public void A_new_row_takes_the_project_the_first_discipline_when_none_is_named_and_a_type_and_a_row_without_a_name_is_refused()
    {
        var rows = C.Classify(Equipment, Profile(), [Row(2, ("tag-number", " P-1 "), ("name", "Pump")), Row(3, ("tag-number", "P-2"), ("name", "Fan"), ("equipment-type", "Fan"), ("discipline", "IN")), Row(4, ("tag-number", "P-3"))], Data()).Rows;

        Assert.Equal(C.Outcomes.New, rows[0].Outcome);
        Assert.Equal("P-1", rows[0].Values["tag-number"]);
        Assert.Equal(5, rows[0].Values["project"]);
        Assert.Equal(3, rows[0].Values["discipline"]);
        Assert.Equal("Unspecified", rows[0].Values["equipment-type"]);
        Assert.Equal("Active", rows[0].Values["status"]);
        Assert.Equal(4, rows[1].Values["discipline"]);
        Assert.Equal("Fan", rows[1].Values["equipment-type"]);
        Assert.Equal(C.Outcomes.Invalid, rows[2].Outcome);   // the model asks a name; the old import wrote an equipment with none
        Assert.Contains(rows[2].Messages, m => m.Field == "name");
    }

    [Fact]
    public void A_row_of_a_held_tag_and_description_updates_it_and_keeps_its_name_type_and_discipline_where_the_file_has_none()
    {
        var held = new Dictionary<string, object?>
        {
            ["project"] = 5, ["tag-number"] = "P-1", ["name"] = "Old name", ["equipment-type"] = "Pump", ["discipline"] = 4, ["description"] = "Feed pump", ["area"] = "U1", ["manufacturer"] = "Acme", ["status"] = "Standby",
        };
        var file = new[]
        {
            Row(2, ("tag-number", "p-1"), ("description", "feed pump"), ("area", "U2")),
            Row(3, ("tag-number", "P-1"), ("description", "Another item of the tag"), ("name", "Another item of the tag")),
        };

        var rows = C.Classify(Equipment, Profile(), file, Data((7, held))).Rows;

        Assert.Equal(C.Outcomes.Update, rows[0].Outcome);
        Assert.Equal(7, rows[0].TargetRecordId);
        var changes = rows[0].Changes!;
        Assert.Equal("U2", changes["area"]);
        Assert.Null(changes["manufacturer"]);          // an empty cell empties the field, as before
        Assert.True(changes.ContainsKey("manufacturer"));
        Assert.False(changes.ContainsKey("discipline"));       // not named in the file: the record keeps its own, not the first of the list
        Assert.False(changes.ContainsKey("equipment-type"));
        Assert.False(changes.ContainsKey("status"));
        Assert.Equal(C.Outcomes.New, rows[1].Outcome);   // the same tag with another description is another equipment
    }

    [Fact]
    public void The_same_tag_and_description_twice_in_the_file_is_a_warning_left_out_of_the_commit()
    {
        var rows = C.Classify(Equipment, Profile(), [Row(2, ("tag-number", "P-1"), ("name", "Pump")), Row(3, ("tag-number", "P-1"), ("name", "pump"))], Data()).Rows;

        Assert.True(rows[0].Include);
        Assert.Equal(C.Outcomes.DuplicateInFile, rows[1].Outcome);
        Assert.Equal(C.Levels.Warning, rows[1].Level);
        Assert.False(rows[1].Include);
    }

    [Fact]
    public void The_import_service_its_operations_its_rows_and_its_two_tables_are_gone_from_the_code()
    {
        var web = typeof(EngineRegistrations).Assembly;
        var application = typeof(PEMS.Application.Common.PemsOperationAttribute).Assembly;

        Assert.Null(web.GetType("PEMS.Web.Functions.Assets.EquipmentImportFunctions"));
        Assert.Null(web.GetType("PEMS.Web.Functions.Assets.EquipmentImportService"));
        Assert.Null(application.GetType("PEMS.Application.Interfaces.IEquipmentImportService"));
        Assert.Null(application.GetType("PEMS.Application.DTOs.EquipmentImportBatchDto"));
        Assert.Null(typeof(PEMS.Domain.Entities.Equipment).Assembly.GetType("PEMS.Domain.Entities.EquipmentImportBatch"));
        Assert.Null(typeof(PEMS.Persistence.Context.PEMSDbContext).GetProperty("EquipmentImportRows"));
    }
}
