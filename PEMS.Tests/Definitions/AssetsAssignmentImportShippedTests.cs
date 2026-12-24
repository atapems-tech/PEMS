using System.Text.Json.Nodes;
using ClosedXML.Excel;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using C = PEMS.Web.Definitions.StagedImportClassifier;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1086: the workbook that assigns equipment to functional locations and the PDF tag scan are import sections of the model <c>assets.equipment</c> on the generic staged import, in
/// place of the deleted services and their tests. Spec tests on the SHIPPED profiles; no database.
/// </summary>
public sealed class AssetsAssignmentImportShippedTests
{
    private static readonly RecordType Equipment = ModelRecords.Parse("assets", "equipment", ShippedDefinitions.Payload("model", "assets.equipment").ToJsonString());

    private static JsonObject Profile(string import) => (JsonObject)ShippedDefinitions.Payload("action", import + "-stage")["parameters"]!;

    private static C.Data Held(params (int Id, string Tag, int? Location)[] equipment)
    {
        var locations = new C.LookupCandidate[]
        {
            new(20, "FL-1", "Loc 1", Compared: new Dictionary<string, string> { ["plant"] = "PL1", ["area"] = "A1", ["unit"] = "" }),
            new(21, "FL-2", "Loc 2"), new(22, "FL-X", "Twin 1"), new(23, "FL-X", "Twin 2"), new(24, "FL-OLD", "Old", Active: false),
        };
        return new C.Data(
            Lookups: new Dictionary<string, IReadOnlyList<C.LookupCandidate>> { ["equipment"] = equipment.Select(e => new C.LookupCandidate(e.Id, e.Tag, null)).ToList(), ["functional-location"] = locations },
            Existing: equipment.Select(e => new C.ExistingTarget(e.Id, new Dictionary<string, object?> { ["id"] = e.Id, ["tag-number"] = e.Tag, ["name"] = "N", ["functional-location"] = e.Location }))
                .ToDictionary(t => C.IdentityKeyOf(Profile("efla"), t.Values), t => t, StringComparer.Ordinal));
    }

    private static C.SourceRow Row(int n, string? tag, string? code, string? plant = null, string? area = null, string? unit = null)
        => new("S", n, new Dictionary<string, string?> { ["tag-number"] = tag, ["functional-location"] = code, ["location-plant"] = plant, ["location-area"] = area, ["location-unit"] = unit });

    [Theory]
    [InlineData("efla", "efla-upload")]
    [InlineData("equipment-scan", "equipment-scan-pdf")]
    public void The_shipped_profiles_are_valid_and_their_actions_and_forms_exist(string import, string upload)
    {
        Assert.Empty(new StagedImportStageAction(null!, null!).ValidateParameters(Profile(import)));
        foreach (var verb in new[] { "stage", "commit", "discard", "reject", "errors", "template", "row-include", "row-exclude" })
            Assert.True(ShippedDefinitions.Exists("action", import + "-" + verb), import + "-" + verb);
        foreach (var form in new[] { "commit", "discard", "reject" }) Assert.True(ShippedDefinitions.Exists("form", import + "-" + form), import + "-" + form);
        Assert.Equal(import + "-stage", (string?)ShippedDefinitions.Payload("form", upload)["actionKey"]);
    }

    [Fact]
    public void The_permissions_are_the_ones_the_operations_had()
    {
        var assign = Profile("efla")["permissions"]!;
        const string module = "EquipmentFunctionalLocationAssignment";
        Assert.Equal([module + ".Create", module + ".Approve", module + ".Delete", module + ".View"], new[] { "stage", "commit", "discard", "read" }.Select(v => (string?)assign[v]));
        Assert.Equal(module + ".Approve", (string?)ShippedDefinitions.Payload("action", "efla-row-replace")["permission"]);
        var scan = Profile("equipment-scan")["permissions"]!;
        Assert.Equal(["EquipmentImport.Create", "EquipmentImport.Approve"], new[] { "stage", "commit" }.Select(v => (string?)scan[v]));
    }

    [Fact]
    public void The_header_is_found_by_any_of_its_old_names_in_the_first_rows()
    {
        using var wb = new XLWorkbook();
        var sheet = wb.Worksheets.Add("Assign");
        sheet.Cell(1, 1).Value = "Assignments";
        sheet.Cell(3, 1).Value = "Tag Number"; sheet.Cell(3, 2).Value = "FL Code"; sheet.Cell(3, 3).Value = "Plant";
        sheet.Cell(4, 1).Value = "P-1"; sheet.Cell(4, 2).Value = "FL-1"; sheet.Cell(4, 3).Value = "PL1";
        var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;

        var result = StagedImportReader.Read(ms, ".xlsx", StagedImportReader.Options.From(Profile("efla"), []));

        Assert.False(result.Refused);
        var row = Assert.Single(result.Rows).Values;
        Assert.Equal(("P-1", "FL-1", "PL1"), (row["tag-number"], row["functional-location"], row["location-plant"]));
    }

    [Fact]
    public void Each_row_gets_the_status_of_the_old_import_and_only_an_exact_row_is_included()
    {
        var rows = C.Classify(Equipment, Profile("efla"),
        [
            Row(2, "P-1", "FL-1"),                     // no location yet
            Row(3, "P-2", "FL-1"),                     // has another one
            Row(4, "P-2", "FL-2"),                     // has this one
            Row(5, "P-404", "FL-1"),
            Row(6, "P-1", "FL-404"),
            Row(7, "P-X", "FL-1"),                     // two equipment with one tag
            Row(8, "P-1", "FL-X"),
            Row(9, "P-1", "FL-1", plant: "PL2"),       // the file says another plant
            Row(10, "P-1", "FL-1", plant: " pl1 ", area: "A1", unit: "U9"),   // the location has no unit: not compared
            Row(11, null, "FL-1"),
            Row(12, "P-1", "FL-OLD"),                  // an inactive location
        ], Held((1, "P-1", null), (2, "P-2", 21), (3, "P-X", null), (4, "P-X", null))).Rows;

        Assert.Equal(["Exact", "AlreadyAssigned", "NoChange", "UnresolvedEquipment", "UnresolvedFunctionalLocation", "ConflictEquipment", "ConflictFunctionalLocation", "ValidationError", "Exact",
            "ValidationError", "UnresolvedFunctionalLocation"], rows.Select(r => r.Status));
        Assert.Equal([2, 10], rows.Where(r => r.Include).Select(r => r.SourceRowNumber));
        Assert.Equal(1, rows[0].TargetRecordId);
        Assert.Equal(["functional-location"], rows[0].Changes!.Keys);
        Assert.Equal(20, rows[0].Changes!["functional-location"]);
        Assert.DoesNotContain(rows, r => r.Outcome == C.Outcomes.New);   // the import never makes equipment
    }

    [Fact]
    public void A_replacement_is_committed_only_after_its_own_confirmation_and_never_over_a_newer_value()
    {
        StagedImportCommit.StagedRow Staged(bool replace) => new(1, 2, StagedImportCommit.Include, C.Levels.Warning, C.Outcomes.AlreadyAssigned, replace, 2);
        Assert.False(StagedImportCommit.Committable(Staged(false)));
        Assert.True(StagedImportCommit.Committable(Staged(true)));

        var changes = new Dictionary<string, object?> { ["functional-location"] = 20 };
        Assert.False(StagedImportConfirm.Overtaken(Profile("efla"), false, changes, new Dictionary<string, object?> { ["functional-location"] = null }));
        Assert.True(StagedImportConfirm.Overtaken(Profile("efla"), false, changes, new Dictionary<string, object?> { ["functional-location"] = 21 }));
        Assert.False(StagedImportConfirm.Overtaken(Profile("efla"), true, changes, new Dictionary<string, object?> { ["functional-location"] = 21 }));

        var set = ShippedDefinitions.Payload("action", "efla-row-replace")["parameters"]!["defaults"]!;
        Assert.True((bool)set["replaceExisting"]!);
        Assert.False((bool)ShippedDefinitions.Payload("action", "efla-row-exclude")["parameters"]!["defaults"]!["replaceExisting"]!);
    }

    [Fact]
    public void A_scan_finds_each_tag_of_the_text_once_and_a_new_one_starts_chosen()
    {
        var spec = StagedImportTextRows.Spec.From(Profile("equipment-scan"))!;

        var rows = StagedImportTextRows.Rows(spec, "see 88-B-9001 and 80-PSH-601305, again 88-B-9001; not 1-A-12 nor AB-12");

        Assert.True(spec.Include);   // SCRUM-1386: as on the old page; a tag the project has is skipped by existing
        Assert.Equal(["80-PSH-601305", "88-B-9001"], rows.Select(r => r.Values["tag-number"]));
        Assert.Empty(StagedImportTextRows.Rows(spec, "  "));
    }

    [Fact]
    public void The_list_of_equipment_imports_holds_the_scans_and_opens_each_with_its_own_import()   // SCRUM-1386
    {
        var source = ShippedDefinitions.Payload("data-source", "equipment-import-batches")["parameters"]!;
        Assert.Equal(["equipment-import-stage", "equipment-scan-stage"], source["where"]!["profileKey"]!["in"]!.AsArray().Select(v => (string)v!));
        var page = ShippedDefinitions.Payload("page", "equipment-import").ToJsonString();
        foreach (var import in new[] { "equipment-import", "equipment-scan" }) Assert.Equal(import + "-stage", (string?)Profile(import)["profile"]);
        Assert.Contains("import=equipment-scan", page);
        Assert.Contains("row.profileKey", page);
    }

    [Fact]
    public void A_scanned_tag_becomes_placeholder_equipment_unless_the_project_has_it()
    {
        var profile = Profile("equipment-scan");
        var held = new Dictionary<string, object?> { ["project"] = 5, ["tag-number"] = "88-b-9001", ["name"] = "Pump" };
        var rows = C.Classify(Equipment, profile, [Row("80-PSH-601305", 1), Row("88-B-9001", 2)],
            new C.Data(new Dictionary<string, object?> { ["project"] = 5, ["discipline"] = 3 }, Existing: new Dictionary<string, C.ExistingTarget> { [C.IdentityKeyOf(profile, held)] = new(9, held) })).Rows;

        Assert.Equal([C.Outcomes.New, C.Outcomes.Existing], rows.Select(r => r.Outcome));
        var made = rows[0].Values;
        Assert.Equal(("80-PSH-601305", "Unspecified", "Active", 5, 3), (made["name"], made["equipment-type"], made["status"], made["project"], made["discipline"]));

        static C.SourceRow Row(string tag, int n) => new("", n, new Dictionary<string, string?> { ["tag-number"] = tag });
    }

    [Theory]
    [InlineData("""{ "field": "a", "pattern": "(" }""", "/textRows/pattern")]
    [InlineData("""{ "field": "a", "pattern": "(?=x)" }""", "/textRows/pattern")]
    [InlineData("""{ "pattern": "x" }""", "/textRows/field")]
    [InlineData("""{ "field": "a", "pattern": "x", "include": "no" }""", "/textRows/include")]
    [InlineData("""{ "field": "a", "pattern": "x", "other": 1 }""", "/textRows/other")]
    public void A_wrong_textRows_is_refused(string json, string path)
    {
        var errors = new List<PEMS.Application.Definitions.DefinitionFieldError>();
        StagedImportTextRows.Validate(JsonNode.Parse(json), errors);
        Assert.Contains(errors, e => e.Pointer == path);
    }
}
