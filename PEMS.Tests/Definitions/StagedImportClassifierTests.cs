using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Web.Definitions;
using Xunit;
using C = PEMS.Web.Definitions.StagedImportClassifier;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1289 (E2-IA2, redesign SCRUM-1250): the pure staged-import classifier v2. Its own input record <see cref="C.SourceRow"/> (sheet, row number, text by field),
/// lookups by text, legacy value maps, split rows, identity keys, in-file repeats, the existing-row modes and the old status texts of every pipeline (spec §3 items 8-16).
/// Synthetic record type <c>desk-ticket</c> only.
/// </summary>
public sealed class StagedImportClassifierTests
{
    private const string TicketJson = """
        { "titleField": "name",
          "fields": [
            { "slug": "tag", "type": "text", "maxLength": 80, "title": { "fa": "برچسب", "en": "Tag" } },
            { "slug": "name", "type": "text", "maxLength": 200, "title": { "fa": "نام", "en": "Name" } },
            { "slug": "area", "type": "text", "maxLength": 100, "title": { "fa": "ناحیه", "en": "Area" } },
            { "slug": "description", "type": "text", "maxLength": 200, "title": { "fa": "شرح", "en": "Description" } },
            { "slug": "discipline", "type": "lookup", "target": "desk.discipline", "title": { "fa": "دیسیپلین", "en": "Discipline" } },
            { "slug": "equipment", "type": "lookup", "target": "desk.equipment", "title": { "fa": "تجهیز", "en": "Equipment" } },
            { "slug": "functional-location", "type": "lookup", "target": "desk.location", "title": { "fa": "مکان", "en": "Location" } },
            { "slug": "point", "type": "lookup", "target": "desk.point", "title": { "fa": "نقطه", "en": "Point" } },
            { "slug": "performed-at", "type": "date", "title": { "fa": "تاریخ انجام", "en": "Performed at" } },
            { "slug": "interval", "type": "number", "title": { "fa": "فاصله", "en": "Interval" } },
            { "slug": "parent-code", "type": "text", "maxLength": 100, "title": { "fa": "کد والد", "en": "Parent code" } },
            { "slug": "identity-key", "type": "text", "maxLength": 400, "title": { "fa": "کلید یکتایی", "en": "Identity key" } } ] }
        """;

    private static readonly RecordType Ticket = ModelRecords.Parse("desk", "ticket", TicketJson);
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en");

    private static JsonObject P(string json) => JsonNode.Parse(json)!.AsObject();

    private static C.SourceRow Row(int n, params (string Field, string? Text)[] values)
        => new("Sheet1", n, values.ToDictionary(v => v.Field, v => v.Text, StringComparer.Ordinal));

    private static IReadOnlyDictionary<string, IReadOnlyList<C.LookupCandidate>> Lookups(params (string Field, C.LookupCandidate[] Rows)[] lookups)
        => lookups.ToDictionary(l => l.Field, l => (IReadOnlyList<C.LookupCandidate>)l.Rows, StringComparer.Ordinal);

    private static readonly C.LookupCandidate[] Disciplines =
    [
        new(1, "ME", "Mechanical", ["Mech", "Mec."]),
        new(2, "EL", "Electrical"),
        new(3, "ME", "Mechanical (old)", Active: false),
    ];

    [Fact]
    public void A_lookup_by_code_name_or_alias_resolves_one_active_row()
    {
        var p = P("""{ "lookups": { "discipline": { "match": ["code", "name", "aliases"] } } }""");
        var data = new C.Data(Lookups: Lookups(("discipline", Disciplines)));

        var result = C.Classify(Ticket, p, [Row(2, ("tag", "T1"), ("discipline", " me ")), Row(3, ("tag", "T2"), ("discipline", "electrical")), Row(4, ("tag", "T3"), ("discipline", "MECH"))], data);

        Assert.All(result.Rows, r => Assert.Equal(C.Outcomes.New, r.Outcome));
        Assert.All(result.Rows, r => Assert.True(r.Include));
        Assert.Equal(new[] { 1, 2, 1 }, result.Rows.Select(r => (int)r.Values["discipline"]!));
    }

    [Fact]
    public void No_match_is_unresolved_and_two_matches_are_a_conflict()
    {
        var p = P("""{ "lookups": { "discipline": { "match": ["code", "name"] } } }""");
        var data = new C.Data(Lookups: Lookups(("discipline", [new(1, "IN", "Instrument"), new(2, "IN", "Instrumentation"), new(3, "XX", "Retired", Active: false)])));

        var result = C.Classify(Ticket, p, [Row(2, ("tag", "T1"), ("discipline", "XX")), Row(3, ("tag", "T2"), ("discipline", "IN"))], data);

        var unresolved = result.Rows[0];
        Assert.Equal(C.Outcomes.Unresolved, unresolved.Outcome);
        Assert.Equal("UnresolvedDiscipline", unresolved.Status);
        Assert.Equal(C.Levels.Error, unresolved.Level);
        Assert.False(unresolved.Include);
        Assert.Equal("Reject", unresolved.Action);
        Assert.Null(unresolved.Values["discipline"]);
        var conflict = result.Rows[1];
        Assert.Equal(C.Outcomes.Ambiguous, conflict.Outcome);
        Assert.Equal("ConflictDiscipline", conflict.Status);
        Assert.Equal(C.Levels.Error, conflict.Level);
        Assert.False(conflict.Include);
        Assert.All(result.Rows, r => Assert.Contains(r.Messages, m => m.Field == "discipline" && !string.IsNullOrEmpty(m.Text.Texts["fa"]) && !string.IsNullOrEmpty(m.Text.Texts["en"])));
    }

    [Fact]
    public void A_lookup_within_a_parent_resolves_the_point_of_that_equipment()
    {
        var p = P("""{ "lookups": { "equipment": { "match": ["code"] }, "point": { "match": ["code"], "within": "equipment" } } }""");
        var data = new C.Data(Lookups: Lookups(
            ("equipment", [new(10, "P-101", "Pump A"), new(11, "P-102", "Pump B")]),
            ("point", [new(100, "PT-1", "Bearing", ParentId: 10), new(101, "PT-1", "Bearing", ParentId: 11)])));

        var result = C.Classify(Ticket, p, [Row(2, ("equipment", "P-102"), ("point", "pt-1")), Row(3, ("equipment", "P-999"), ("point", "PT-1"))], data);

        Assert.Equal(C.Outcomes.New, result.Rows[0].Outcome);
        Assert.Equal(11, result.Rows[0].Values["equipment"]);
        Assert.Equal(101, result.Rows[0].Values["point"]);
        Assert.Equal(C.Outcomes.Unresolved, result.Rows[1].Outcome);
        Assert.Equal("UnresolvedEquipment", result.Rows[1].Status);
        Assert.Null(result.Rows[1].Values["point"]);
    }

    [Fact]
    public void A_soft_lookup_that_fails_warns_and_leaves_the_field_empty()
    {
        var p = P("""{ "lookups": { "equipment": { "match": ["code"], "missing": "warn" } } }""");
        var data = new C.Data(Lookups: Lookups(("equipment", [new(10, "WO-1", "Order")])));

        var row = C.Classify(Ticket, p, [Row(2, ("tag", "T1"), ("equipment", "WO-404"))], data).Rows.Single();

        Assert.Equal(C.Outcomes.New, row.Outcome);
        Assert.Equal(C.Levels.Warning, row.Level);
        Assert.True(row.Include);
        Assert.Null(row.Values["equipment"]);
        var warning = Assert.Single(row.Messages);
        Assert.Equal("equipment", warning.Field);
        Assert.Contains("WO-404", warning.Text.Texts["en"]);
        Assert.Contains("WO-404", warning.Text.Texts["fa"]);
        Assert.Null(row.ErrorText(En));
    }

    [Fact]
    public void Legacy_values_are_mapped_before_conversion()
    {
        var p = P("""{ "values": { "interval": { "Weekly": "7", "Monthly": "30" } } }""");

        var result = C.Classify(Ticket, p, [Row(2, ("tag", "T1"), ("interval", " weekly ")), Row(3, ("tag", "T2"), ("interval", "Monthly")), Row(4, ("tag", "T3"), ("interval", "Yearly"))]);

        Assert.Equal(7, result.Rows[0].Values["interval"]);
        Assert.Equal(30, result.Rows[1].Values["interval"]);
        Assert.Equal(C.Outcomes.Invalid, result.Rows[2].Outcome);
        Assert.Equal("Interval: invalid value 'Yearly'", result.Rows[2].ErrorText(En));
    }

    [Fact]
    public void A_cell_with_several_codes_splits_into_rows_and_a_parent_row()
    {
        var p = P("""
            { "split": { "field": "tag", "separators": [",", ";"], "parent": { "tag": "{area}", "name": "{area}" }, "link": "parent-code" },
              "identityKey": ["tag"] }
            """);

        var result = C.Classify(Ticket, p, [Row(5, ("tag", "A1, A2;a1"), ("name", "Unit 85"), ("area", "Unit 85")), Row(6, ("tag", "B1"), ("name", "Unit 86"), ("area", "Unit 86"))]);

        Assert.Equal(4, result.Rows.Count);
        var parent = result.Rows[0];
        Assert.True(parent.IsSplitParent);
        Assert.Equal("Unit 85", parent.Values["tag"]);
        Assert.Equal("Unit 85", parent.Values["name"]);
        Assert.Null(parent.ParentKey);
        Assert.Equal(new[] { "A1", "A2" }, result.Rows.Skip(1).Take(2).Select(r => (string)r.Values["tag"]!));
        Assert.All(result.Rows.Skip(1).Take(2), r => { Assert.Equal("Unit 85", r.ParentKey); Assert.Equal("Unit 85", r.Values["parent-code"]); Assert.False(r.IsSplitParent); });
        Assert.All(result.Rows.Take(3), r => Assert.Equal(5, r.SourceRowNumber));
        var single = result.Rows[3];
        Assert.Equal("B1", single.Values["tag"]);
        Assert.Null(single.ParentKey);
        Assert.False(single.IsSplitParent);
        Assert.Equal(6, single.SourceRowNumber);
        Assert.All(result.Rows, r => Assert.Equal(C.Outcomes.New, r.Outcome));
    }

    [Fact]
    public void The_identity_key_may_use_a_resolved_id_the_date_only_and_a_coalesce()
    {
        var p = P("""
            { "lookups": { "equipment": { "match": ["code"] } },
              "identityKey": ["equipment", { "date": "performed-at" }, { "coalesce": ["description", "name"] }] }
            """);
        var data = new C.Data(Lookups: Lookups(("equipment", [new(10, "P-101", "Pump")])));

        var result = C.Classify(Ticket, p,
        [
            Row(2, ("equipment", "P-101"), ("performed-at", "2026-03-04T10:30:00"), ("description", ""), ("name", " Pump   Seal ")),
            Row(3, ("equipment", "p-101"), ("performed-at", "2026-03-04T16:00:00"), ("description", "PUMP SEAL"), ("name", "Other")),
        ], data);

        Assert.Equal("10|2026-03-04|pump seal", result.Rows[0].IdentityKey);
        Assert.Equal("10|2026-03-04|pump seal", result.Rows[0].Values["identity-key"]);
        Assert.Equal(C.Outcomes.New, result.Rows[0].Outcome);
        Assert.Equal(result.Rows[0].IdentityKey, result.Rows[1].IdentityKey);
        Assert.Equal(C.Outcomes.DuplicateInFile, result.Rows[1].Outcome);
    }

    [Fact]
    public void A_repeat_in_the_file_warns_and_is_excluded_but_another_name_for_the_same_code_is_an_error()
    {
        var p = P("""{ "identityKey": ["tag"], "conflictOn": ["name"], "inFileDuplicate": "warn" }""");

        var result = C.Classify(Ticket, p, [Row(2, ("tag", "T1"), ("name", "Pump")), Row(3, ("tag", "t1"), ("name", "pump")), Row(4, ("tag", "T1"), ("name", "Valve"))]);

        Assert.Equal(C.Outcomes.New, result.Rows[0].Outcome);
        var repeat = result.Rows[1];
        Assert.Equal(C.Outcomes.DuplicateInFile, repeat.Outcome);
        Assert.Equal(C.Levels.Warning, repeat.Level);
        Assert.False(repeat.Include);
        Assert.Contains("2", repeat.Messages.Single().Text.Texts["en"]);
        Assert.Contains("2", repeat.Messages.Single().Text.Texts["fa"]);
        var contradiction = result.Rows[2];
        Assert.Equal(C.Outcomes.Contradiction, contradiction.Outcome);
        Assert.Equal(C.Levels.Error, contradiction.Level);
        Assert.False(contradiction.Include);

        var strict = C.Classify(Ticket, P("""{ "identityKey": ["tag"], "inFileDuplicate": "error" }"""), [Row(2, ("tag", "T1")), Row(3, ("tag", "T1"))]);
        Assert.Equal(C.Levels.Error, strict.Rows[1].Level);
    }

    private static readonly C.ExistingTarget OldT1 = new(7, new Dictionary<string, object?> { ["tag"] = "T1", ["name"] = "Old", ["area"] = "U1", ["description"] = null });

    private static C.Data ExistingT1 => new(Existing: new Dictionary<string, C.ExistingTarget> { ["t1"] = OldT1 });

    [Theory]
    [InlineData("skip", "Old", "Existing", false, "")]
    [InlineData("skip", "New", "Conflict", false, "")]
    [InlineData("update", "New", "Update", true, "description,name")]
    [InlineData("fill-blanks", "New", "Update", true, "description")]
    [InlineData("confirm", "New", "AlreadyAssigned", false, "name")]
    [InlineData("never", "New", "DuplicateExisting", false, "")]
    public void Existing_rows_follow_the_mode(string mode, string name, string outcome, bool include, string changed)
    {
        var p = P($$"""{ "identityKey": ["tag"], "conflictOn": ["name"], "existing": "{{mode}}" }""");

        var row = C.Classify(Ticket, p, [Row(2, ("tag", "T1"), ("name", name), ("area", "U1"), ("description", "D"))], ExistingT1).Rows.Single();

        Assert.Equal(outcome, row.Outcome);
        Assert.Equal(include, row.Include);
        Assert.Equal(7, row.TargetRecordId);
        Assert.Equal(changed, string.Join(",", (row.Changes ?? new Dictionary<string, object?>()).Keys.Order(StringComparer.Ordinal)));
    }

    [Fact]
    public void An_update_overwrites_blank_cells_with_null_except_the_keepWhenBlank_fields()
    {
        var p = P("""{ "identityKey": ["tag"], "existing": { "mode": "update", "keepWhenBlank": ["name"] } }""");

        var row = C.Classify(Ticket, p, [Row(2, ("tag", "T1"), ("name", ""), ("area", " "))], ExistingT1).Rows.Single();

        Assert.Equal(C.Outcomes.Update, row.Outcome);
        Assert.True(row.Include);
        var change = Assert.Single(row.Changes!);
        Assert.Equal("area", change.Key);
        Assert.Null(change.Value);
    }

    [Theory]
    [InlineData("update")]
    [InlineData("confirm")]
    [InlineData("fill-blanks")]
    public void The_same_value_on_the_target_is_NoChange(string mode)
    {
        var p = P($$"""{ "identityKey": ["tag"], "conflictOn": ["name", "area"], "existing": "{{mode}}" }""");

        var row = C.Classify(Ticket, p, [Row(2, ("tag", "T1"), ("name", "old"), ("area", " U1 "))], ExistingT1).Rows.Single();

        Assert.Equal(C.Outcomes.NoChange, row.Outcome);
        Assert.Equal("NoChange", row.Status);
        Assert.False(row.Include);
        Assert.Equal(7, row.TargetRecordId);
    }

    [Theory]
    [InlineData("efla", "Exact,AlreadyAssigned,NoChange,UnresolvedEquipment,UnresolvedFunctionalLocation,ConflictEquipment,ConflictFunctionalLocation,ValidationError")]
    [InlineData("fl", "New,Existing,Conflict,Invalid")]
    [InlineData("history", "New,Duplicate,UnresolvedEquipment,ValidationError")]
    [InlineData("mrs", "New,MatchedExisting,DuplicateInBatch,Invalid")]
    [InlineData("avl", "Valid,Invalid,DuplicateInFile,DuplicateExisting")]
    public void Each_old_pipeline_keeps_its_status_texts(string pipeline, string expected)
    {
        var equipment = new C.LookupCandidate[] { new(10, "P-101", "Pump A"), new(11, "P-102", "Pump B"), new(12, "P-X", "Twin 1"), new(13, "P-X", "Twin 2") };
        var locations = new C.LookupCandidate[] { new(20, "FL-1", "Loc 1"), new(21, "FL-2", "Loc 2"), new(22, "FL-X", "Twin 1"), new(23, "FL-X", "Twin 2") };
        var byId = new Dictionary<string, C.ExistingTarget>
        {
            ["11"] = new(1, new Dictionary<string, object?> { ["equipment"] = 11, ["functional-location"] = 20 }),
            ["t1"] = new(2, new Dictionary<string, object?> { ["tag"] = "T1", ["name"] = "Old" }),
        };
        var data = new C.Data(Lookups: Lookups(("equipment", equipment), ("functional-location", locations)), Existing: byId);
        (string Json, C.SourceRow[] Rows) setup = pipeline switch
        {
            "efla" => ("""
                { "statuses": { "new": "Exact", "invalid": "ValidationError" }, "identityKey": ["equipment"], "conflictOn": ["functional-location"], "existing": "confirm", "existingFirst": true,
                  "lookups": { "equipment": { "match": ["code"] }, "functional-location": { "match": ["code"] } } }
                """,
                new[]
                {
                    Row(2, ("equipment", "P-101"), ("functional-location", "FL-1")),
                    Row(3, ("equipment", "P-102"), ("functional-location", "FL-2")),
                    Row(4, ("equipment", "P-102"), ("functional-location", "FL-1")),
                    Row(5, ("equipment", "P-404"), ("functional-location", "FL-1")),
                    Row(6, ("equipment", "P-101"), ("functional-location", "FL-404")),
                    Row(7, ("equipment", "P-X"), ("functional-location", "FL-1")),
                    Row(8, ("equipment", "P-101"), ("functional-location", "FL-X")),
                    Row(9, ("equipment", "P-101"), ("functional-location", "FL-1"), ("interval", "abc")),
                }),
            "fl" => ("""{ "statuses": { "new": "New", "duplicateInFile": "Conflict", "contradiction": "Conflict" }, "identityKey": ["tag"], "conflictOn": ["name"], "existing": "skip", "existingFirst": true }""",
                new[] { Row(2, ("tag", "T2"), ("name", "A")), Row(3, ("tag", "T1"), ("name", "Old")), Row(4, ("tag", "T1"), ("name", "New")), Row(5, ("tag", "T3"), ("interval", "x")) }),
            "history" => ("""{ "statuses": { "new": "New", "duplicateExisting": "Duplicate", "invalid": "ValidationError" }, "identityKey": ["tag"], "existing": "never", "lookups": { "equipment": { "match": ["code"] } } }""",
                new[] { Row(2, ("tag", "T2"), ("equipment", "P-101")), Row(3, ("tag", "T1"), ("equipment", "P-101")), Row(4, ("tag", "T3"), ("equipment", "P-404")), Row(5, ("tag", "T4"), ("interval", "x")) }),
            "mrs" => ("""{ "statuses": { "new": "New", "existing": "MatchedExisting", "duplicateInFile": "DuplicateInBatch" }, "identityKey": ["tag"], "existing": "skip" }""",
                new[] { Row(2, ("tag", "T2")), Row(3, ("tag", "T1")), Row(4, ("tag", "T2")), Row(5, ("tag", "T3"), ("interval", "x")) }),
            _ => ("""{ "identityKey": ["tag"] }""",
                new[] { Row(2, ("tag", "T2")), Row(3, ("tag", "T3"), ("interval", "x")), Row(4, ("tag", "T2")), Row(5, ("tag", "T1")) }),
        };

        var result = C.Classify(Ticket, P(setup.Json), setup.Rows, data);

        Assert.Equal(expected, string.Join(",", result.Rows.Select(r => r.Status)));
        if (pipeline == "fl") Assert.Equal("Create,Skip,Conflict,Reject", string.Join(",", result.Rows.Select(r => r.Action)));
        if (pipeline == "efla") Assert.Equal(new[] { true, false, false, false, false, false, false, false }, result.Rows.Select(r => r.Include));
    }

    [Fact]
    public void Avl_classification_is_unchanged()
    {
        JsonObject Payload(string kind, string key) =>
            PEMS.Tests.TestSupport.ShippedDefinitions.Load(kind, key)!["payload"]!.AsObject();
        var avl = ModelRecords.Parse("supply", "avl-entry", Payload("model", "supply.avl-entry").ToJsonString());
        var p = Payload("action", "avl-import-stage")["parameters"]!.AsObject();
        var identity = EntityJsonNames(p["identityKey"]);
        var existingKey = StagedImportParser.BuildIdentityKey(new Dictionary<string, object?> { ["list-version"] = 5, ["discipline"] = "Electrical", ["equipment-group-code"] = "EL-02", ["company-name"] = "Siemens", ["origin"] = "Germany" }, identity);
        var data = new C.Data(Context: new Dictionary<string, object?> { ["list-version"] = 5 },
            Existing: new Dictionary<string, C.ExistingTarget> { [existingKey] = new(0, new Dictionary<string, object?>()) }, UserName: "tester");

        C.SourceRow Avl(int n, string? discipline, string? code, string? group, string? company, string? origin, string? page = null)
            => Row(n, ("discipline", discipline), ("equipment-group-code", code), ("equipment-group-name", group), ("company-name", company), ("origin", origin), ("brand-model", null),
                ("approval-status", null), ("expiry-date", null), ("source-page", page), ("source-row", null), ("notes", null));

        var result = C.Classify(avl, p,
        [
            Avl(2, "Mechanical", "me-01", "Pumps", "  Sulzer   AG ", "Switzerland"),
            Avl(3, "mechanical", "ME-01", "Pumps", "sulzer ag", "SWITZERLAND"),
            Avl(4, "Mechanical", "ME-02", "Valves", "", "Italy"),
            Avl(5, "Mechanical", "ME-03", "Fans", "Acme", "Iran", page: "abc"),
            Avl(6, "Electrical", "EL-02", "Switchgear", "Siemens", "Germany"),
        ], data);

        Assert.Equal("Valid,DuplicateInFile,Invalid,Invalid,DuplicateExisting", string.Join(",", result.Rows.Select(r => r.Status)));
        Assert.Equal(new[] { true, false, false, false, false }, result.Rows.Select(r => r.Include));
        var valid = result.Rows[0];
        Assert.Equal("ME-01", valid.Values["equipment-group-code"]);
        Assert.Equal("Sulzer AG", valid.Values["company-name"]);
        Assert.Equal("Approved", valid.Values["approval-status"]);
        Assert.Equal("Unmatched", valid.Values["match-status"]);
        Assert.Equal(5, valid.Values["list-version"]);
        Assert.Equal(StagedImportParser.BuildIdentityKey(valid.Values, identity), valid.IdentityKey);
        Assert.Equal(valid.IdentityKey, valid.Values["identity-key"]);
        Assert.Null(valid.ErrorText(En));
        Assert.Equal("Company / Manufacturer: required", result.Rows[2].ErrorText(En));
        Assert.Equal("Source page: invalid value 'abc'", result.Rows[3].ErrorText(En));
        Assert.Equal((1, 2, 2), (result.Count(C.Outcomes.New), result.Count(C.Outcomes.Invalid), result.Count(C.Outcomes.DuplicateInFile) + result.Count(C.Outcomes.DuplicateExisting)));
    }

    // SCRUM-1250 (ERP round 1, assets): the required fields of an import row are asked after the row is known to be new or held

    [Fact]
    public void A_required_field_left_empty_is_fine_when_the_update_keeps_the_records_own_value()
    {
        var p = P("""{ "identityKey": ["tag"], "required": ["name", "area"], "existing": { "mode": "update", "keepWhenBlank": ["name"] } }""");

        var rows = C.Classify(Ticket, p, [Row(2, ("tag", "T1"), ("name", ""), ("area", "U2")), Row(3, ("tag", "T1 "), ("name", "N"), ("area", ""))], ExistingT1).Rows;

        Assert.Equal(C.Outcomes.Update, rows[0].Outcome);
        Assert.Equal("area", Assert.Single(rows[0].Changes!).Key);
        Assert.Equal(C.Outcomes.Invalid, rows[1].Outcome);   // area is not a kept field: empty stays an error
    }

    [Fact]
    public void A_new_row_takes_the_onCreate_values_before_its_required_fields_are_asked_and_a_held_row_does_not()
    {
        var p = P("""{ "identityKey": ["tag"], "required": ["name"], "onCreate": { "name": "{tag}", "area": "Unspecified" }, "existing": { "mode": "update", "keepWhenBlank": ["name", "area"] } }""");

        var rows = C.Classify(Ticket, p, [Row(2, ("tag", "T9"), ("name", ""), ("area", "")), Row(3, ("tag", "T1"), ("name", ""), ("area", ""))], ExistingT1).Rows;

        Assert.Equal(C.Outcomes.New, rows[0].Outcome);
        Assert.Equal("T9", rows[0].Values["name"]);
        Assert.Equal("Unspecified", rows[0].Values["area"]);
        Assert.Equal(C.Outcomes.NoChange, rows[1].Outcome);   // the record keeps its own name and area
        Assert.Null(rows[1].Values["area"]);
    }

    [Fact]
    public void The_first_row_of_else_first_does_not_replace_the_value_a_kept_field_already_has()
    {
        var spec = """ "identityKey": ["tag"], "lookups": { "discipline": { "match": ["code"], "else": "first" } } """;
        var held = new C.ExistingTarget(7, new Dictionary<string, object?> { ["tag"] = "T1", ["name"] = "Old", ["discipline"] = 2 });
        var data = new C.Data(Lookups: Lookups(("discipline", Disciplines)), Existing: new Dictionary<string, C.ExistingTarget> { ["t1"] = held });
        C.SourceRow[] file = [Row(2, ("tag", "T1"), ("name", "Old"), ("discipline", "no such code")), Row(3, ("tag", "T2"), ("name", "New"), ("discipline", ""))];

        var kept = C.Classify(Ticket, P("{" + spec + """, "existing": { "mode": "update", "keepWhenBlank": ["discipline"] } }"""), file, data).Rows;
        var replaced = C.Classify(Ticket, P("{" + spec + """, "existing": "update" }"""), file, data).Rows;

        Assert.Equal(C.Outcomes.NoChange, kept[0].Outcome);
        Assert.Equal(Disciplines.Where(d => d.Active).Min(d => d.Id), kept[1].Values["discipline"]);   // a new row still takes the first row
        Assert.Equal(C.Outcomes.Update, replaced[0].Outcome);   // without keepWhenBlank the behaviour of before
        Assert.Equal("discipline", Assert.Single(replaced[0].Changes!).Key);
    }

    private static List<string> EntityJsonNames(JsonNode? node) => node is JsonArray a ? a.Select(x => x!.GetValue<string>()).ToList() : [];
}
