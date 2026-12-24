using System.Text.Json.Nodes;
using ClosedXML.Excel;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using Xunit;
using C = PEMS.Web.Definitions.StagedImportClassifier;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1350 (ERP round 1, e08): the condition reading workbook import is the import <c>reading-import</c> of the SHIPPED model <c>reliability.condition-reading</c> on the generic staged
/// import; its own service, operations, staging tables and review page are deleted. Spec tests on the shipped profile for what the old service did: the header row found by its words, the
/// header aliases, a row without tags and date skipped, the point resolved by the equipment tag and the point tag (none: unresolved, several: conflict, an inactive point is no match), a field
/// error before a failed lookup, the key point + reading date against the file and against the stored readings, the old status words, and at the commit the alarm flag from the point's
/// thresholds and the evaluation by the worst active limit that holds the value. Pure: a workbook built in the test, no database.
/// </summary>
public sealed class ConditionReadingImportShippedTests
{
    private static JsonObject Profile() => (JsonObject)ShippedDefinitions.Payload("action", "reading-import-stage")["parameters"]!;

    private static RecordType Type() => ModelRecords.Parse("reliability", "condition-reading", ShippedDefinitions.Payload("model", "reliability.condition-reading"));

    [Fact]
    public void The_shipped_profile_is_valid_and_its_actions_sources_and_pages_exist()
    {
        Assert.Empty(new StagedImportStageAction(null!, null!).ValidateParameters(Profile()));
        Assert.Equal("reliability.condition-reading", (string?)Profile()["recordType"]);
        foreach (var verb in new[] { "commit", "discard", "reject", "errors", "template", "row-include", "row-exclude" })
            Assert.True(ShippedDefinitions.Exists("action", "reading-import-" + verb), verb);
        Assert.True(ShippedDefinitions.Exists("data-source", "reading-import-batches-grid"));
        Assert.True(ShippedDefinitions.Exists("page", "reading-import"));   // the page of the screen core.reading-import
        Assert.False(ShippedDefinitions.Exists("page", "reading-import-review"));   // the generic review page took it over
        foreach (var form in new[] { "upload", "commit", "discard", "reject" })
            Assert.True(ShippedDefinitions.Exists("form", "reading-import-" + form), form);
    }

    [Fact]
    public void The_model_adopts_the_readings_table_by_name()
    {
        var adopt = (JsonObject)ShippedDefinitions.Payload("model", "reliability.condition-reading")["adopt"]!;
        Assert.Equal("ConditionReadings", (string?)adopt["table"]!["name"]);
        Assert.Equal("ConditionReadingId", (string?)adopt["table"]!["key"]);
        Assert.Equal("ConditionMonitoringPointId", (string?)adopt["columns"]!["point"]);
    }

    [Fact]
    public void The_rights_of_the_old_import_are_the_rights_of_the_profile()
    {
        var permissions = (JsonObject)Profile()["permissions"]!;
        Assert.Equal("ConditionReadingImport.Create", (string?)permissions["stage"]);
        Assert.Equal("ConditionReadingImport.Approve", (string?)permissions["commit"]);
        Assert.Equal("ConditionReadingImport.Delete", (string?)permissions["discard"]);
        Assert.Equal("ConditionReadingImport.View", (string?)permissions["read"]);
    }

    private static MemoryStream Book()
    {
        using var wb = new XLWorkbook();
        var sheet = wb.Worksheets.Add("Readings");
        sheet.Cell(1, 1).Value = "Vibration route of unit 100";
        string[] head = ["Equipment Tag", "Point Tag", "Measurement Date", "Reading", "Source", "Remarks"];
        for (var c = 0; c < head.Length; c++) sheet.Cell(2, c + 1).Value = head[c];
        sheet.Cell(3, 1).Value = "P-101"; sheet.Cell(3, 2).Value = "VIB-DE"; sheet.Cell(3, 3).Value = "2026-03-01"; sheet.Cell(3, 4).Value = "4.5"; sheet.Cell(3, 5).Value = "Route"; sheet.Cell(3, 6).Value = "ok";
        sheet.Cell(4, 4).Value = "9.9"; sheet.Cell(4, 6).Value = "a note without tags and date";   // skipped without a word, as the old import did
        sheet.Cell(5, 1).Value = "P-102"; sheet.Cell(5, 2).Value = "VIB-DE"; sheet.Cell(5, 3).Value = "2026-03-02"; sheet.Cell(5, 4).Value = "2.1";
        var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;
        return ms;
    }

    [Fact]
    public void The_header_row_is_found_by_its_words_the_old_aliases_are_read_and_a_row_without_tags_and_date_is_skipped()
    {
        var result = StagedImportReader.Read(Book(), ".xlsx", StagedImportReader.Options.From(Profile(), ["reading-date"]));

        Assert.False(result.Refused);
        Assert.Equal(2, Assert.Single(result.Sheets).HeaderRow);   // the title row above it is not the header
        Assert.Equal(2, result.Rows.Count);
        var first = result.Rows[0].Values;
        Assert.Equal("P-101", first["equipment-tag"]);
        Assert.Equal("VIB-DE", first["point"]);
        Assert.StartsWith("2026-03-01", first["reading-date"]);
        Assert.Equal("4.5", first["value"]);
        Assert.Equal("Route", first["source"]);
        Assert.Equal("ok", first["notes"]);
        Assert.Equal("P-102", result.Rows[1].Values["equipment-tag"]);
    }

    // the points: one tag on two equipment, two points of one equipment whose tags differ by case only, an inactive point
    private static readonly IReadOnlyDictionary<string, IReadOnlyList<C.LookupCandidate>> Pools = new Dictionary<string, IReadOnlyList<C.LookupCandidate>>
    {
        ["point"] =
        [
            new(1, "VIB-DE", "VIB-DE", null, true, 7, "P-101"), new(2, "VIB-DE", "VIB-DE", null, true, 8, "P-102"),
            new(3, "TEMP", "TEMP", null, true, 7, "P-101"), new(4, "temp", "temp", null, true, 7, "P-101"), new(5, "OLD", "OLD", null, false, 7, "P-101"),
        ],
    };

    private static C.SourceRow Row(int number, string? tag, string? point, string? date, string? value = "4.5", string? source = null)
        => new("Readings", number, new Dictionary<string, string?>
        {
            ["equipment-tag"] = tag, ["point"] = point, ["reading-date"] = date, ["value"] = value, ["source"] = source,
        });

    private static IReadOnlyList<C.ClassifiedRow> Classify(IEnumerable<C.SourceRow> rows, IReadOnlyDictionary<string, C.ExistingTarget>? existing = null)
        => C.Classify(Type(), Profile(), rows, new C.Data(null, Pools, existing)).Rows;

    [Fact]
    public void A_row_is_new_and_takes_the_point_of_its_equipment_tag_and_point_tag()
    {
        var rows = Classify([Row(3, " p-101 ", " vib-de ", "2026-03-01T08:00:00", "1,234.5"), Row(4, "P-102", "VIB-DE", "2026-03-01T08:00:00", source: " Route ")]);

        Assert.All(rows, r => { Assert.Equal("New", r.Status); Assert.True(r.Include); Assert.Equal(C.Levels.Valid, r.Level); });
        Assert.Equal(1, rows[0].Values["point"]);     // the tags are matched without case and outer spaces, as the old import did
        Assert.Equal(2, rows[1].Values["point"]);     // the same point tag on another equipment is another point
        Assert.Equal(1234.5m, Convert.ToDecimal(rows[0].Values["value"], System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("Manual", rows[0].Values["source"]);     // an empty source is Manual
        Assert.Equal("Route", rows[1].Values["source"]);
        Assert.Equal("OBSERVED", rows[0].Values["provenance"]);
    }

    [Fact]
    public void A_missing_tag_date_or_value_is_a_validation_error_an_unknown_point_is_unresolved_and_two_of_one_tag_conflict()
    {
        var rows = Classify([
            Row(3, "", "VIB-DE", "2026-03-01T08:00:00"), Row(4, "P-101", "", "2026-03-01T08:00:00"), Row(5, "P-101", "VIB-DE", ""), Row(6, "P-101", "VIB-DE", "2026-03-01T08:00:00", "high"),
            Row(7, "P-101", "NOPE", "2026-03-01T08:00:00"), Row(8, "P-999", "VIB-DE", "2026-03-01T08:00:00"), Row(9, "P-101", "Temp", "2026-03-01T08:00:00"), Row(10, "P-101", "OLD", "2026-03-01T08:00:00"),
            Row(11, "P-101", "NOPE", "2026-03-01T08:00:00", "high"),
        ]);

        Assert.Equal(["ValidationError", "ValidationError", "ValidationError", "ValidationError", "UnresolvedPoint", "UnresolvedPoint", "ConflictPoint", "UnresolvedPoint", "ValidationError"],
            rows.Select(r => r.Status));   // an inactive point is not a match; a value that is no number is reported before the point that is not found (the old order of the checks)
        Assert.All(rows, r => { Assert.False(r.Include); Assert.Equal(C.Levels.Error, r.Level); });
    }

    [Fact]
    public void The_same_point_and_reading_date_twice_in_the_file_is_a_duplicate_that_is_not_written()
    {
        var rows = Classify([
            Row(3, "P-101", "VIB-DE", "2026-03-01T08:00:00"),
            Row(4, "p-101", "vib-de", "2026-03-01T08:00:00", "5.5"),
            Row(5, "P-101", "VIB-DE", "2026-03-01T15:30:00"),   // another time of the same day is another reading
            Row(6, "P-102", "VIB-DE", "2026-03-01T08:00:00"),
        ]);

        Assert.Equal(["New", "Duplicate", "New", "New"], rows.Select(r => r.Status));
        Assert.False(rows[1].Include);
        Assert.Equal(C.Levels.Warning, rows[1].Level);
    }

    [Fact]
    public void A_stored_reading_of_the_same_point_and_date_makes_the_file_row_a_duplicate_that_is_not_written()
    {
        var stored = new Dictionary<string, object?> { ["point"] = 1, ["reading-date"] = new DateTime(2026, 3, 1, 8, 0, 0) };
        var existing = new Dictionary<string, C.ExistingTarget> { [C.IdentityKeyOf(Profile(), stored)] = new(500, stored) };

        var rows = Classify([Row(3, "P-101", "VIB-DE", "2026-03-01T08:00:00"), Row(4, "P-102", "VIB-DE", "2026-03-01T08:00:00")], existing);

        Assert.Equal(["Duplicate", "New"], rows.Select(r => r.Status));
        Assert.False(rows[0].Include);
        Assert.Equal(500, rows[0].TargetRecordId);
        Assert.True(rows[1].Include);
    }

    // ---- the commit: the values a new reading takes from its point (profile fill)

    private static JsonObject Fill() => (JsonObject)Profile()[StagedImportFill.Property]!;

    private static IReadOnlyDictionary<string, object?> Limit(int id, string status, decimal? low, decimal? high, bool lowInclusive = true, bool highInclusive = true)
        => new Dictionary<string, object?>
        {
            ["EvaluationLimitId"] = id, ["EvaluationProfileId"] = 3, ["Status"] = status, ["LowValue"] = low, ["HighValue"] = high, ["LowInclusive"] = lowInclusive, ["HighInclusive"] = highInclusive, ["IsActive"] = true,
        };

    private static readonly IReadOnlyList<IReadOnlyDictionary<string, object?>> Limits =
        [Limit(1, "Normal", null, 4m, highInclusive: false), Limit(2, "Warning", 4m, 7m), Limit(3, "Alarm", 7m, 11m, lowInclusive: false), Limit(4, "Critical", 11m, null, lowInclusive: false), Limit(5, "Alarm", 6m, 8m)];

    private static string? Graded(object? value)
        => StagedImportFill.Pick((JsonObject)((JsonObject)((JsonArray)Fill()["read"]!)[2]!)["band"]!, Limits, value)?["Status"] as string;

    [Fact]
    public void The_evaluation_is_the_worst_limit_that_holds_the_value_with_the_edges_as_the_limit_says()
    {
        Assert.Equal("Normal", Graded(3.99m));
        Assert.Equal("Warning", Graded(4m));       // 4 is outside Normal (high not inclusive) and inside Warning
        Assert.Equal("Alarm", Graded(6.5m));       // Warning and Alarm overlap: the worse one
        Assert.Equal("Alarm", Graded(7m));         // inside Warning and the second Alarm
        Assert.Equal("Alarm", Graded(11m));
        Assert.Equal("Critical", Graded(11.01m));
        Assert.Equal("Critical", Graded(11.01));   // the number of an expression is a double
        Assert.Null(StagedImportFill.Pick((JsonObject)((JsonObject)((JsonArray)Fill()["read"]!)[2]!)["band"]!, [], 5m));   // no active limit: not evaluated
    }

    private static Dictionary<string, object?> Filled(decimal value, IReadOnlyDictionary<string, object?> point, IReadOnlyDictionary<string, object?> profile, IReadOnlyDictionary<string, object?> limit)
    {
        var row = new Dictionary<string, object?> { ["point"] = 1, ["reading-date"] = new DateTime(2026, 3, 1, 8, 0, 0), ["value"] = value, ["evaluation-status"] = "NotEvaluated" };
        var read = new Dictionary<string, IReadOnlyDictionary<string, object?>> { ["point"] = point, ["profile"] = profile, ["limit"] = limit };
        Assert.Null(StagedImportFill.Set(Type(), Fill(), row, read, null, new DateTime(2026, 3, 2)));
        return row;
    }

    private static readonly IReadOnlyDictionary<string, object?> Nothing = new Dictionary<string, object?>();

    [Fact]
    public void A_new_reading_takes_the_alarm_flag_from_the_thresholds_of_its_point_and_the_profile_with_its_version_and_status()
    {
        var point = new Dictionary<string, object?> { ["ConditionMonitoringPointId"] = 1, ["AlarmThresholdLow"] = 1m, ["AlarmThresholdHigh"] = 7m, ["EvaluationProfileId"] = 3 };
        var profile = new Dictionary<string, object?> { ["EvaluationProfileId"] = 3, ["Version"] = 2 };

        var high = Filled(7.5m, point, profile, Limits[2]);
        Assert.True(high["is-alarm"] is true);
        Assert.Equal(3, Convert.ToInt32(high["evaluation-profile"], System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(2, Convert.ToInt32(high["evaluation-profile-version"], System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("Alarm", high["evaluation-status"]);

        Assert.True(Filled(7m, point, profile, Limits[1])["is-alarm"] is false);   // on the threshold is no alarm
        Assert.True(Filled(0.5m, point, profile, Limits[0])["is-alarm"] is true);  // under the low threshold
        Assert.Equal("NotEvaluated", Filled(5m, point, profile, Nothing)["evaluation-status"]);   // no limit holds the value
    }

    [Fact]
    public void A_point_without_thresholds_and_profile_gives_no_alarm_and_no_evaluation()
    {
        var bare = Filled(99m, new Dictionary<string, object?> { ["ConditionMonitoringPointId"] = 1, ["AlarmThresholdLow"] = null, ["AlarmThresholdHigh"] = null, ["EvaluationProfileId"] = null }, Nothing, Nothing);

        Assert.True(bare["is-alarm"] is false);
        Assert.Null(bare["evaluation-profile"]);
        Assert.Null(bare["evaluation-profile-version"]);
        Assert.Equal("NotEvaluated", bare["evaluation-status"]);
    }

    // ---- the generic parts this import brought (checked on small profiles)

    private static List<DefinitionFieldError> Checked(string json)
    {
        var errors = new List<DefinitionFieldError>();
        StagedImportFill.Validate((JsonObject)JsonNode.Parse(json)!, errors);
        return errors;
    }

    [Fact]
    public void A_fill_or_a_parent_code_of_a_wrong_shape_is_refused_at_its_pointer()
    {
        Assert.Empty(Checked("""{ "fill": { "read": [ { "as": "a", "entity": "X", "id": "values.x" }, { "as": "b", "entity": "Y", "where": { "P": "a.Q", "On": true } } ], "set": { "f": "coalesce(b.R, a.S)" } } }"""));
        Assert.Contains(Checked("""{ "fill": { "read": [ { "as": "a", "entity": "X" } ], "set": { "f": "1" } } }"""), e => e.Pointer == "/fill/read/0");   // neither id nor where
        Assert.Contains(Checked("""{ "fill": { "read": [ { "as": "a", "entity": "X", "id": "values.x" } ], "set": { "f": "b.R" } } }"""), e => e.Pointer == "/fill/set/f");   // b was not read
        Assert.Contains(Checked("""{ "fill": { "read": [ { "as": "a", "entity": "X", "id": "a.x" } ], "set": { "f": "1" } } }"""), e => e.Pointer == "/fill/read/0/id");   // a read sees the earlier ones only
        Assert.Contains(Checked("""{ "fill": { "read": [ { "as": "a", "entity": "X", "where": { "P": 1 }, "band": { "value": "values.x", "by": "S" } } ], "set": { "f": "1" } } }"""), e => e.Pointer == "/fill/read/0/band");
        Assert.Contains(Checked("""{ "fill": { "read": [] } }"""), e => e.Pointer == "/fill/set");
        Assert.Empty(Checked("""{ "lookups": { "p": { "parent": "ParentId", "parentCode": { "entity": "X", "code": "Code", "source": "parent-text" } } } }"""));
        Assert.Contains(Checked("""{ "lookups": { "p": { "parentCode": { "entity": "X", "code": "Code", "source": "parent-text" } } } }"""), e => e.Pointer == "/lookups/p/parent");
        Assert.Contains(Checked("""{ "lookups": { "p": { "parent": "ParentId", "parentCode": { "entity": "X" } } } }"""), e => e.Pointer == "/lookups/p/parentCode");
    }

    [Fact]
    public void Without_invalid_first_a_failed_lookup_names_the_outcome_as_before()
    {
        var profile = Profile();
        profile.Remove("invalidFirst");

        var row = Assert.Single(C.Classify(Type(), profile, [Row(3, "P-101", "NOPE", "2026-03-01T08:00:00", "high")], new C.Data(null, Pools, null)).Rows);

        Assert.Equal("UnresolvedPoint", row.Status);
    }
}
