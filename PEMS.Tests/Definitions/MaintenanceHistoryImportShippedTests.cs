using System.Text.Json.Nodes;
using ClosedXML.Excel;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using Xunit;
using C = PEMS.Web.Definitions.StagedImportClassifier;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1): the maintenance history workbook import is the import <c>history-import</c> of the SHIPPED model <c>work.maintenance-history</c> on the generic staged import; its
/// own service, operations and review page are deleted. Spec tests on the shipped profile for what the old service did: the header row found by its words, the header aliases, the equipment
/// resolved by its tag (none: unresolved, several: conflict), a work order that is not found leaves a warning and no link, the key equipment + day + action + technician against the file and
/// against the stored rows, and the old status words. Pure: a workbook built in the test, no database.
/// </summary>
public sealed class MaintenanceHistoryImportShippedTests
{
    private static JsonObject Profile() => (JsonObject)ShippedDefinitions.Payload("action", "history-import-stage")["parameters"]!;

    private static RecordType Type() => ModelRecords.Parse("work", "maintenance-history", ShippedDefinitions.Payload("model", "work.maintenance-history"));

    [Fact]
    public void The_shipped_profile_is_valid_and_its_actions_sources_and_pages_exist()
    {
        Assert.Empty(new StagedImportStageAction(null!, null!).ValidateParameters(Profile()));
        Assert.Equal("work.maintenance-history", (string?)Profile()["recordType"]);
        foreach (var verb in new[] { "commit", "discard", "reject", "errors", "template", "row-include", "row-exclude" })
            Assert.True(ShippedDefinitions.Exists("action", "history-import-" + verb), verb);
        Assert.True(ShippedDefinitions.Exists("data-source", "history-import-batches-grid"));
        Assert.True(ShippedDefinitions.Exists("page", "history-import"));   // the page of the screen core.history-import
        Assert.False(ShippedDefinitions.Exists("page", "history-import-review"));   // the generic review page took it over
        foreach (var form in new[] { "upload", "commit", "discard", "reject" })
            Assert.True(ShippedDefinitions.Exists("form", "history-import-" + form), form);
    }

    [Fact]
    public void The_rights_of_the_old_import_are_the_rights_of_the_profile()
    {
        var permissions = (JsonObject)Profile()["permissions"]!;
        Assert.Equal("MaintenanceHistoryImport.Create", (string?)permissions["stage"]);
        Assert.Equal("MaintenanceHistoryImport.Approve", (string?)permissions["commit"]);
        Assert.Equal("MaintenanceHistoryImport.Delete", (string?)permissions["discard"]);
        Assert.Equal("MaintenanceHistoryImport.View", (string?)permissions["read"]);
    }

    private static MemoryStream Book()
    {
        using var wb = new XLWorkbook();
        var sheet = wb.Worksheets.Add("History");
        sheet.Cell(1, 1).Value = "Plant maintenance records";
        string[] head = ["Equipment Tag", "Service Date", "WO Number", "Finding", "Action", "Performed By", "Duration", "Cost", "Remarks"];
        for (var c = 0; c < head.Length; c++) sheet.Cell(2, c + 1).Value = head[c];
        sheet.Cell(3, 1).Value = "P-101"; sheet.Cell(3, 2).Value = "2026-03-01"; sheet.Cell(3, 3).Value = "WO-2026-0007"; sheet.Cell(3, 4).Value = "seal leak";
        sheet.Cell(3, 5).Value = "Seal replaced"; sheet.Cell(3, 6).Value = "A. Tech"; sheet.Cell(3, 7).Value = "3.5"; sheet.Cell(3, 8).Value = "120"; sheet.Cell(3, 9).Value = "ok";
        sheet.Cell(4, 1).Value = "P-102"; sheet.Cell(4, 2).Value = "2026-03-02"; sheet.Cell(4, 5).Value = "Bearing greased";
        var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;
        return ms;
    }

    [Fact]
    public void The_header_row_is_found_by_its_words_and_the_old_header_aliases_are_read()
    {
        var result = StagedImportReader.Read(Book(), ".xlsx", StagedImportReader.Options.From(Profile(), ["execution-date"]));

        Assert.False(result.Refused);
        Assert.Equal(2, Assert.Single(result.Sheets).HeaderRow);   // the title row above it is not the header
        Assert.Equal(2, result.Rows.Count);
        var first = result.Rows[0].Values;
        Assert.Equal("P-101", first["equipment"]);
        Assert.StartsWith("2026-03-01", first["execution-date"]);
        Assert.Equal("WO-2026-0007", first["work-order"]);
        Assert.Equal("seal leak", first["finding"]);
        Assert.Equal("Seal replaced", first["action-taken"]);
        Assert.Equal("A. Tech", first["technician"]);
        Assert.Equal("3.5", first["duration-hours"]);
        Assert.Equal("120", first["cost"]);
        Assert.Equal("ok", first["description"]);
    }

    private static readonly IReadOnlyDictionary<string, IReadOnlyList<C.LookupCandidate>> Pools = new Dictionary<string, IReadOnlyList<C.LookupCandidate>>
    {
        ["equipment"] = [new(7, "P-101", "P-101"), new(8, "P-102", "P-102"), new(9, "TWIN", "TWIN"), new(10, "twin", "twin"), new(11, "OLD-1", "OLD-1", null, false)],
        ["work-order"] = [new(70, "WO-2026-0007", "WO-2026-0007")],
    };

    private static C.SourceRow Row(int number, string? tag, string? date, string? action = "Seal replaced", string? technician = "A. Tech", string? workOrder = null, string? hours = null)
        => new("History", number, new Dictionary<string, string?>
        {
            ["equipment"] = tag, ["execution-date"] = date, ["action-taken"] = action, ["technician"] = technician, ["work-order"] = workOrder, ["duration-hours"] = hours,
        });

    private static IReadOnlyList<C.ClassifiedRow> Classify(IEnumerable<C.SourceRow> rows, IReadOnlyDictionary<string, C.ExistingTarget>? existing = null)
        => C.Classify(Type(), Profile(), rows, new C.Data(null, Pools, existing)).Rows;

    [Fact]
    public void A_row_with_a_known_tag_is_new_and_takes_the_equipment_and_the_work_order()
    {
        var row = Assert.Single(Classify([Row(3, " p-101 ", "2026-03-01T00:00:00", workOrder: "wo-2026-0007", hours: "3.5")]));

        Assert.Equal("New", row.Status);
        Assert.True(row.Include);
        Assert.Equal(C.Levels.Valid, row.Level);
        Assert.Equal(7, row.Values["equipment"]);     // the tag is matched without case and outer spaces, as the old import did
        Assert.Equal(70, row.Values["work-order"]);
        Assert.Equal(3.5m, Convert.ToDecimal(row.Values["duration-hours"], System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void A_missing_tag_or_date_is_a_validation_error_an_unknown_tag_is_unresolved_and_two_of_one_tag_conflict()
    {
        var rows = Classify([Row(3, "", "2026-03-01T00:00:00"), Row(4, "P-101", ""), Row(5, "NOPE", "2026-03-01T00:00:00"), Row(6, "Twin", "2026-03-01T00:00:00"), Row(7, "OLD-1", "2026-03-01T00:00:00")]);

        Assert.Equal(["ValidationError", "ValidationError", "UnresolvedEquipment", "ConflictEquipment", "UnresolvedEquipment"], rows.Select(r => r.Status));   // an inactive equipment is not a match
        Assert.All(rows, r => { Assert.False(r.Include); Assert.Equal(C.Levels.Error, r.Level); });
    }

    [Fact]
    public void A_work_order_that_is_not_found_leaves_a_warning_and_the_row_is_written_without_the_link()
    {
        var row = Assert.Single(Classify([Row(3, "P-101", "2026-03-01T00:00:00", workOrder: "WO-0000")]));

        Assert.Equal("New", row.Status);
        Assert.True(row.Include);
        Assert.Equal(C.Levels.Warning, row.Level);
        Assert.Null(row.Values.GetValueOrDefault("work-order"));
    }

    [Fact]
    public void The_same_equipment_day_action_and_technician_twice_in_the_file_is_a_duplicate_that_is_not_written()
    {
        var rows = Classify([
            Row(3, "P-101", "2026-03-01T08:00:00"),
            Row(4, "p-101", "2026-03-01T15:30:00", action: "  seal REPLACED ", technician: "a. tech"),   // the same day, the texts without case and outer spaces
            Row(5, "P-101", "2026-03-02T08:00:00"),
            Row(6, "P-101", "2026-03-01T08:00:00", technician: "B. Tech"),
        ]);

        Assert.Equal(["New", "Duplicate", "New", "New"], rows.Select(r => r.Status));
        Assert.False(rows[1].Include);
        Assert.Equal(C.Levels.Warning, rows[1].Level);
    }

    [Fact]
    public void A_stored_row_of_the_same_key_makes_the_file_row_a_duplicate_that_is_not_written()
    {
        var stored = new Dictionary<string, object?> { ["equipment"] = 7, ["execution-date"] = new DateTime(2026, 3, 1, 10, 0, 0), ["action-taken"] = "Seal replaced", ["technician"] = "A. Tech" };
        var existing = new Dictionary<string, C.ExistingTarget> { [C.IdentityKeyOf(Profile(), stored)] = new(500, stored) };

        var rows = Classify([Row(3, "P-101", "2026-03-01T00:00:00"), Row(4, "P-102", "2026-03-01T00:00:00")], existing);

        Assert.Equal(["Duplicate", "New"], rows.Select(r => r.Status));
        Assert.False(rows[0].Include);
        Assert.Equal(500, rows[0].TargetRecordId);
        Assert.True(rows[1].Include);
    }
}
