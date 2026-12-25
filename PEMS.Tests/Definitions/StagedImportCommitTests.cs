using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;
using Xunit;
using C = PEMS.Web.Definitions.StagedImportCommit;
using O = PEMS.Web.Definitions.StagedImportClassifier.Outcomes;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1305 (E2-A, IA3): the commit plan (<see cref="StagedImportCommit.Plan"/>), the profile loading and batch rules (<see cref="StagedImportProfile"/>), the v2 profile checks,
/// the permissions override (G5) and the include rule of staged-import-row (spec §3, tests first, StagedImportCommitTests 1-16). Synthetic record type <c>desk-ticket</c> only.
/// </summary>
public sealed class StagedImportCommitTests
{
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en");

    private static JsonObject P(string json) => JsonNode.Parse(json)!.AsObject();

    private static C.StagedRow Row(int id, string outcome = O.New, string? level = "Valid", string? decision = C.Include, string? group = null, string? parentKey = null,
        bool splitParent = false, string? splitKey = null, string? status = null, bool replace = false)
        => new(id, id, decision, level, outcome, replace, null, group, parentKey, splitParent, splitKey, status);

    private static IReadOnlyList<string> Kinds(C.Planned plan) => plan.Steps.Select(s => s.Kind + (s.RowId is { } id ? ":" + id.ToString(CultureInfo.InvariantCulture) : "")).ToList();

    private sealed class Store(params PublishedDefinition[] items) : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult(items.FirstOrDefault(i => i.Kind == kind && i.Key == key));
    }

    private static PublishedDefinition Action(string key, string handler, string parameters)
        => new("action", key, "core", 1, $$"""{ "kind": "handler", "handler": "{{handler}}", "parameters": {{parameters}} }""", "h-" + key);

    private const string StageParameters = """
        { "profile": "desk-ticket-stage", "recordType": "desk-ticket", "mappingVersion": "desk-v1",
          "columns": { "tag": ["Tag No", "Tag"], "name": ["Item Name"] },
          "identityKey": ["tag", { "coalesce": ["description", "name"] }],
          "permissions": { "commit": "Desk.ImportApprove" } }
        """;

    private static readonly Store Profiles = new(
        Action("desk-ticket-stage", "record.import.stage", StageParameters),
        Action("desk-ticket-commit-old", "record.import.commit", """{ "recordType": "desk-ticket" }"""),
        Action("desk-other-stage", "record.import.stage", """{ "recordType": "desk-other", "mappingVersion": "v1", "columns": { "A": "a" } }"""));

    // ---- the plan ----

    [Fact]
    public void All_or_nothing_plans_no_write_when_one_row_has_an_error()
    {
        var plan = C.Plan([Row(1), Row(2, O.Invalid, "Error", "Exclude"), Row(3)], new C.Options(C.AllOrNothing), null);

        Assert.NotNull(plan.Refusal);
        Assert.Empty(plan.Steps);
        Assert.True(plan.UndoAllOnRefusal);

        var clean = C.Plan([Row(1), Row(3)], new C.Options(C.AllOrNothing), null);
        Assert.Null(clean.Refusal);
        Assert.True(clean.UndoAllOnRefusal);   // a refusal while writing undoes everything
        Assert.Equal(["begin", "create:1", "create:3", "batch", "commit"], Kinds(clean));
    }

    [Fact]
    public void A_group_commit_plans_one_unit_per_group()
    {
        var plan = C.Plan([Row(1, group: "S-1"), Row(2, group: "S-2"), Row(3, group: "S-1")], new C.Options(C.Group, "strategy"), null);

        Assert.Null(plan.Refusal);
        Assert.False(plan.UndoAllOnRefusal);
        Assert.Equal(["begin", "unit", "create:1", "create:3", "unit", "create:2", "batch", "commit"], Kinds(plan));
        Assert.Equal(["1", "2"], plan.Steps.Where(s => s.Kind == C.Steps.Unit).Select(s => s.Unit!));
    }

    [Fact]
    public void Parents_are_planned_before_children_and_an_excluded_parent_falls_back_to_the_existing_one()
    {
        // row 5 is the split parent of 6 and 7 (key "AREA-1"); row 8 is a child of "AREA-2", whose parent row 4 the reviewer excluded
        var rows = new[]
        {
            Row(4, splitParent: true, splitKey: "AREA-2", decision: "Exclude"),
            Row(6, parentKey: "AREA-1"),
            Row(5, splitParent: true, splitKey: "AREA-1"),
            Row(7, parentKey: "AREA-1"),
            Row(8, parentKey: "AREA-2"),
        };

        var plan = C.Plan(rows, new C.Options(ParentKey: "parent"), null);

        Assert.Equal(["begin", "create:5", "create:6", "create:7", "create:8", "batch", "commit"], Kinds(plan));
        Assert.Equal(5, plan.Steps.Single(s => s.RowId == 6).ParentRowId);
        Assert.Equal(5, plan.Steps.Single(s => s.RowId == 7).ParentRowId);
        Assert.Null(plan.Steps.Single(s => s.RowId == 8).ParentRowId);   // the existing parent is found by its code when the commit runs
    }

    [Fact]
    public void A_partial_commit_takes_the_selected_rows_and_never_an_invalid_one()
    {
        var rows = new[] { Row(1, status: "New"), Row(2, status: "New"), Row(3, O.DuplicateExisting, "Warning", "Exclude", status: "MatchedExisting"), Row(4, O.Invalid, "Error", "Exclude", status: "Invalid") };
        var partial = new C.Options(Partial: true);

        Assert.Equal(["begin", "create:2", "batch", "commit"], Kinds(C.Plan(rows, partial, new C.Selection([2], null))));
        Assert.Equal(["begin", "create:1", "create:2", "batch", "commit"], Kinds(C.Plan(rows, partial, new C.Selection([], "New"))));
        Assert.Equal(["begin", "batch", "commit"], Kinds(C.Plan(rows, partial, new C.Selection([3], null))));   // a matched existing row is not written
        Assert.NotNull(C.Plan(rows, partial, new C.Selection([1, 4], null)).Refusal);   // invalid rows are rejected, never committed
        Assert.NotNull(C.Plan(rows, partial, new C.Selection([], "Invalid")).Refusal);
        Assert.NotNull(C.Plan(rows, partial, null).Refusal);   // nothing chosen
        Assert.Equal(["begin", "batch", "commit"], Kinds(C.Plan([Row(1, decision: C.Rejected, status: "New")], partial, new C.Selection([1], null))));   // a rejected row stays closed
    }

    [Fact]
    public void Including_an_error_row_is_refused()
    {
        // the commit: an included error row refuses the whole commit (EFLA)
        var plan = C.Plan([Row(1), Row(2, O.Unresolved, "Error", C.Include)], new C.Options(), null);
        Assert.NotNull(plan.Refusal);
        Assert.Equal("An included row has errors. Exclude it, or fix the file and stage it again.", plan.Refusal!.Resolve(En));

        // the review: the rule of staged-import-row refuses to include it
        var json = PEMS.Tests.TestSupport.ShippedDefinitions.Load("record-type", "staged-import-row")!["payload"]!.ToJsonString();
        var rowType = RecordTypeKind.Parse("staged-import-row", json);
        var none = new Dictionary<string, IReadOnlyDictionary<string, object?>>();
        var noCounts = new Dictionary<RecordRule, IReadOnlyDictionary<string, object?>>();
        var broken = RecordRules.Broken(rowType.Rules!, new Dictionary<string, object?> { ["decision"] = "Include", ["level"] = "Error" }, none, noCounts, DateTime.Today);
        Assert.NotNull(broken);
        Assert.Equal("decision", broken!.Field);
        Assert.Null(RecordRules.Broken(rowType.Rules!, new Dictionary<string, object?> { ["decision"] = "Include", ["level"] = "Warning" }, none, noCounts, DateTime.Today));
        Assert.Null(RecordRules.Broken(rowType.Rules!, new Dictionary<string, object?> { ["decision"] = "Exclude", ["level"] = "Error" }, none, noCounts, DateTime.Today));
        Assert.Null(RecordRules.Broken(rowType.Rules!, new Dictionary<string, object?> { ["decision"] = "Include", ["level"] = null }, none, noCounts, DateTime.Today));   // a row staged before v2
    }

    [Fact]
    public void The_commit_plan_runs_in_one_transaction_and_rows_mode_still_skips_a_refused_row()
    {
        var update = Row(3, O.Update) with { TargetRecordId = 40 };
        var plan = C.Plan([Row(1), Row(2, O.DuplicateExisting, "Warning", "Exclude"), update, Row(4, O.AlreadyAssigned, "Warning", C.Include, replace: true), Row(5, O.AlreadyAssigned, "Warning", C.Include)],
            new C.Options(Hook: "desk.post-tickets"), null);

        Assert.Equal(["begin", "create:1", "update:3", "update:4", "hook", "batch", "commit"], Kinds(plan));
        Assert.Single(plan.Steps, s => s.Kind == C.Steps.Begin);
        Assert.Single(plan.Steps, s => s.Kind == C.Steps.Commit);
        Assert.Equal(C.Steps.Commit, plan.Steps[^1].Kind);
        Assert.False(plan.UndoAllOnRefusal);   // rows mode: a row refused by compute or rules is skipped and counted; the others stay
    }

    [Fact]
    public void A_row_staged_before_v2_reads_as_today()
    {
        var valid = C.StagedRow.FromStaged(new Dictionary<string, object?> { ["id"] = 7, ["rowNumber"] = 3, ["decision"] = "Include", ["classification"] = "Valid" });
        var duplicate = C.StagedRow.FromStaged(new Dictionary<string, object?> { ["id"] = 8, ["rowNumber"] = 4, ["decision"] = "Include", ["classification"] = "DuplicateExisting" });

        Assert.Equal(O.New, valid.Outcome);
        Assert.True(C.Committable(valid));
        Assert.False(C.Committable(duplicate));   // the old commit took only Include + Valid
        Assert.Equal(["begin", "create:7", "batch", "commit"], Kinds(C.Plan([valid, duplicate], new C.Options(), null)));
    }

    // ---- the profile ----

    public static TheoryData<string, string> BadProperties => new()
    {
        { """ "sheets": { "mode": "some" } """, "/sheets/mode" },
        { """ "sheets": { "mode": "named" } """, "/sheets/name" },
        { """ "header": { "detect": { "scan": 6 } } """, "/header/detect/keys" },
        { """ "header": { "detect": { "keys": ["tag"], "match": "like" } } """, "/header/detect/match" },
        { """ "header": { "row": 99 } """, "/header/row" },
        { """ "header": { "missing": "ignore" } """, "/header/missing" },
        { """ "skipRowWhen": { "blank": "Not A Name" } """, "/skipRowWhen/blank" },
        { """ "columns": { "tag": 0 } """, "/columns/tag" },
        { """ "columns": { "tag": [] } """, "/columns/tag" },
        { """ "lookups": { "discipline": { "match": ["code", "colour"] } } """, "/lookups/discipline/match" },
        { """ "lookups": { "discipline": { "missing": "skip" } } """, "/lookups/discipline/missing" },
        { """ "values": { "interval": "1M" } """, "/values" },
        { """ "split": { "separators": [","] } """, "/split/field" },
        { """ "identityKey": [{ "first": ["a"] }] """, "/identityKey/0" },
        { """ "existing": "merge" """, "/existing" },
        { """ "existing": { "mode": "update", "keepWhenBlank": "name" } """, "/existing/keepWhenBlank" },
        { """ "inFileDuplicate": "skip" """, "/inFileDuplicate" },
        { """ "commit": { "mode": "batch" } """, "/commit/mode" },
        { """ "commit": { "mode": "group" } """, "/commit/groupBy" },
        { """ "commit": { "flush": 0 } """, "/commit/flush" },
        { """ "commit": { "partial": "yes" } """, "/commit/partial" },
        { """ "commit": { "chunk": 5 } """, "/commit/chunk" },
        { """ "hooks": { "after": "desk.post" } """, "/hooks/after" },
        { """ "hooks": { "commit": "Desk Post" } """, "/hooks/commit" },
        { """ "permissions": { "approve": "Desk.Approve" } """, "/permissions/approve" },
        { """ "permissions": { "commit": "" } """, "/permissions/commit" },
        { """ "profile": "Desk Stage" """, "/profile" },
        { """ "statuses": { "new": 1 } """, "/statuses" },
        { """ "template": { "example": [1] } """, "/template" },
    };

    /// <summary>A valid stage profile with <paramref name="extra"/> (JSON properties) set over it.</summary>
    private static JsonObject Stage(string extra = "")
    {
        var stage = P("""{ "recordType": "desk-ticket", "mappingVersion": "desk-v1", "columns": { "Tag": "tag" } }""");
        foreach (var (name, value) in P("{ " + extra + " }")) stage[name] = value?.DeepClone();
        return stage;
    }

    [Theory]
    [MemberData(nameof(BadProperties))]
    public void New_profile_properties_validate_and_bad_ones_are_refused_at_their_pointer(string property, string pointer)
    {
        var errors = new StagedImportStageAction(null!, null!).ValidateParameters(Stage(property.Trim()));
        Assert.Contains(errors, e => e.Pointer == pointer);
    }

    [Fact]
    public void A_full_v2_profile_validates_cleanly()
    {
        var full = P("""
            { "profile": "desk-ticket-stage", "recordType": "desk-ticket", "mappingVersion": "desk-v1", "folder": "desk/imports",
              "sheets": { "mode": "all", "skip": ["report"] },
              "header": { "detect": { "scan": 6, "keys": ["tag", "itemname"], "match": "contains" }, "missing": "skip-sheet", "required": ["tag"] },
              "skipRowWhen": { "blank": "tag" }, "sheetField": "area",
              "columns": { "tag": ["Tag No", "Tag"], "name": ["Item Name", "Description"], "interval": 4 },
              "lookups": { "discipline": { "match": ["code", "name", "import-aliases"], "missing": "warn", "code": "code", "aliases": "importAliases" } },
              "values": { "interval": { "1M": "30" } },
              "split": { "field": "tag", "separators": [",", ";"], "parent": { "name": "{area}" }, "link": "parentCode" },
              "identityKey": ["project", "tag", { "coalesce": ["description", "name"] }, { "date": "performedAt" }],
              "existing": { "mode": "update", "keepWhenBlank": ["name"] }, "existingFirst": false, "inFileDuplicate": "warn", "conflictOn": ["name"],
              "commit": { "mode": "group", "groupBy": "tag", "parentKey": "parent", "partial": true, "auto": false, "flush": 200 },
              "hooks": { "parse": "desk.read-blocks", "validate": "desk.check-ticket", "commit": "desk.post-tickets" },
              "permissions": { "stage": "Desk.ImportCreate", "commit": "Desk.ImportApprove", "discard": "Desk.ImportDelete", "reject": "Desk.ImportApprove" },
              "template": { "example": { "tag": "T-100", "name": "Pump" } },
              "statuses": { "new": "New", "invalid": "ValidationError" }, "actions": { "new": "Create" } }
            """);
        Assert.Empty(new StagedImportStageAction(null!, null!).ValidateParameters(full));
        Assert.Empty(new StagedImportCommitAction(null!).ValidateParameters(P("""{ "recordType": "desk-ticket", "profile": "desk-ticket-stage", "redirect": "/p/staged-import-review?batchId={id}" }""")));
        Assert.Empty(new StagedImportDiscardAction(null!).ValidateParameters(P("""{ "recordType": "desk-ticket", "profile": "desk-ticket-stage" }""")));
        Assert.Empty(new StagedImportRejectAction(null!).ValidateParameters(P("""{ "recordType": "desk-ticket", "profile": "desk-ticket-stage" }""")));
        Assert.Contains(new StagedImportRejectAction(null!).ValidateParameters(P("""{ "recordType": "desk-ticket", "profile": "Desk Stage" }""")), e => e.Pointer == "/profile");
    }

    private sealed class Grants(string permission, string role) : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? p, IReadOnlyCollection<string> roles, CancellationToken ct = default)
            => Task.FromResult(p is null || (p == permission && roles.Contains(role)));
    }

    [Fact]
    public async Task The_permissions_override_replaces_the_target_create_check_only_when_given()
    {
        var target = RecordTypeKind.Parse("desk-ticket", """
            { "permissions": { "create": "Desk.Create" },
              "fields": [ { "name": "tag", "type": "text", "maxLength": 80, "title": { "fa": "برچسب", "en": "Tag" } } ] }
            """);
        using var services = new ServiceCollection().AddSingleton<IDefinitionAccess>(new Grants("Desk.ImportApprove", "Approver")).BuildServiceProvider();
        var profile = P(StageParameters);
        string[] approver = ["Approver"];
        string[] clerk = ["Clerk"];

        Assert.Equal("Desk.ImportApprove", StagedImportProfile.Permission(profile, StagedImportGate.Commit));
        Assert.Null(StagedImportProfile.Permission(profile, StagedImportGate.Discard));
        // commit: the profile's permission, not the target's create right (which only Desk.Create would give)
        Assert.True(await StagedImportGate.MayAsync(services, target, profile, StagedImportGate.Commit, approver, CancellationToken.None));
        Assert.False(await StagedImportGate.MayAsync(services, target, profile, StagedImportGate.Commit, clerk, CancellationToken.None));
        // discard names none: the target's create right, as before (the approver does not have Desk.Create)
        Assert.False(await StagedImportGate.MayAsync(services, target, profile, StagedImportGate.Discard, approver, CancellationToken.None));
        // without permissions at all: the target's create right
        Assert.False(await StagedImportGate.MayAsync(services, target, Stage(), StagedImportGate.Commit, approver, CancellationToken.None));
    }

    [Fact]
    public void A_stage_with_a_profile_writes_it_as_the_batch_profileKey()
        => Assert.Equal("desk-ticket-stage", StagedImportProfile.BatchKey(P(StageParameters), "desk-ticket"));

    [Fact]
    public void A_stage_without_a_profile_writes_the_target_type_key_as_today()
        => Assert.Equal("desk-ticket", StagedImportProfile.BatchKey(Stage(), "desk-ticket"));

    [Fact]
    public async Task A_commit_with_a_profile_reads_the_identity_key_from_the_stage_action()
    {
        var own = P("""{ "recordType": "desk-ticket", "profile": "desk-ticket-stage", "identityKey": ["tag"], "redirect": "/p/staged-import-review?batchId={id}" }""");

        var (profile, refusal) = await StagedImportProfile.OfAsync(Profiles, own, CancellationToken.None);
        Assert.Null(refusal);
        var (parameters, different) = StagedImportProfile.ForBatch(own, profile, "desk-ticket-stage", "desk-ticket");

        Assert.Null(different);
        Assert.Equal("""["tag",{"coalesce":["description","name"]}]""", parameters!["identityKey"]!.ToJsonString());
        Assert.Equal("/p/staged-import-review?batchId={id}", (string?)parameters["redirect"]);   // the action's own redirect
        Assert.Equal("Desk.ImportApprove", StagedImportProfile.Permission(parameters, StagedImportGate.Commit));
    }

    [Fact]
    public async Task An_old_batch_whose_profileKey_is_the_target_type_uses_the_commits_own_parameters()
    {
        var own = P("""{ "recordType": "desk-ticket", "profile": "desk-ticket-stage", "identityKey": ["tag"] }""");
        var (profile, _) = await StagedImportProfile.OfAsync(Profiles, own, CancellationToken.None);

        var (parameters, different) = StagedImportProfile.ForBatch(own, profile, "desk-ticket", "desk-ticket");

        Assert.Null(different);
        Assert.Same(own, parameters);
    }

    [Fact]
    public async Task The_avl_commit_without_a_profile_keeps_its_own_identityKey()
    {
        var own = PEMS.Tests.TestSupport.ShippedDefinitions.Load("action", "avl-import-commit")!["payload"]!["parameters"]!.AsObject();

        var (profile, refusal) = await StagedImportProfile.OfAsync(Profiles, own, CancellationToken.None);
        Assert.Null(refusal);
        Assert.Same(own, profile);
        var (parameters, different) = StagedImportProfile.ForBatch(own, profile, "avl-entry", "avl-entry");

        Assert.Null(different);
        Assert.Equal("""["listVersionId","discipline","equipmentGroupCode","companyName","origin"]""", parameters!["identityKey"]!.ToJsonString());
    }

    [Theory]
    [InlineData("desk-missing-stage")]       // no such action
    [InlineData("desk-ticket-commit-old")]   // an action, but not a stage
    [InlineData("desk-other-stage")]         // a stage of another record type
    public async Task A_profile_that_names_a_missing_or_non_stage_action_is_refused(string key)
    {
        var (profile, refusal) = await StagedImportProfile.OfAsync(Profiles, P($$"""{ "recordType": "desk-ticket", "profile": "{{key}}" }"""), CancellationToken.None);

        Assert.Null(profile);
        Assert.Equal("The import profile is not available.", refusal!.Resolve(En));
    }

    [Fact]
    public async Task A_batch_of_another_profile_is_refused()
    {
        var own = P("""{ "recordType": "desk-ticket", "profile": "desk-ticket-stage" }""");
        var (profile, _) = await StagedImportProfile.OfAsync(Profiles, own, CancellationToken.None);

        Assert.Equal("This batch belongs to a different import.", StagedImportProfile.ForBatch(own, profile, "desk-ticket-other-stage", "desk-ticket").Refusal!.Resolve(En));
        // a commit with no profile does not take a batch staged with one
        var plain = P("""{ "recordType": "desk-ticket" }""");
        Assert.NotNull(StagedImportProfile.ForBatch(plain, plain, "desk-ticket-stage", "desk-ticket").Refusal);
    }

    [Fact]
    public void The_resolved_json_keeps_the_outcome_changes_and_split_keys_for_the_commit()
    {
        var classified = new StagedImportClassifier.ClassifiedRow("Sheet1", 4, O.Update, "Update", "Update", "Valid", true, "t-1", new Dictionary<string, object?> { ["tag"] = "AREA-1" },
            new Dictionary<string, object?> { ["name"] = "Pump", ["area"] = null }, 40, [], true, "ROOT");

        var row = C.StagedRow.FromStaged(new Dictionary<string, object?>
        {
            ["id"] = 9, ["rowNumber"] = 4, ["decision"] = "Include", ["level"] = "Valid", ["classification"] = "Update", ["rowStatus"] = "Update", ["targetRecordId"] = 40,
            ["resolvedJson"] = C.ResolvedJson(classified, "tag"),
        });

        Assert.Equal(O.Update, row.Outcome);
        Assert.True(row.IsSplitParent);
        Assert.Equal("AREA-1", row.SplitKey);
        Assert.Equal("ROOT", row.ParentKey);
        Assert.Equal("""{"name":"Pump","area":null}""", C.StagedRow.ChangesOf(C.ResolvedJson(classified, "tag")).ToJsonString());   // a blank cell clears the field
    }

    [Fact]
    public void A_direct_import_answers_with_the_old_counts_text()
    {
        var rows = new List<StagedImportClassifier.ClassifiedRow>
        {
            new("csv", 2, O.New, "Valid", "Create", "Valid", true, "a", new Dictionary<string, object?>(), null, null, [], false, null),
            new("csv", 3, O.DuplicateInFile, "DuplicateInFile", "Skip", "Warning", false, "a", new Dictionary<string, object?>(), null, null, [], false, null),
            new("csv", 4, O.Invalid, "Invalid", "Reject", "Error", false, "", new Dictionary<string, object?>(), null, null,
                [new StagedImportClassifier.Message("name", "required", "Error", TranslatableTextOf("name: required", "name: الزامی است"))], false, null),
        };
        var counts = C.Counts.Of(rows);
        var result = new C.Result(1, 0, 0, 0, [], null, []);

        Assert.Equal("Import finished: 1 added, 1 duplicates skipped, 1 invalid skipped. | Row 4: name: required", C.DirectMessage(rows, counts, result).Resolve(En));
    }

    [Fact]
    public void SCRUM_1379_a_group_that_is_undone_takes_its_line_links_with_it()
    {
        var total = new C.Unit(null);
        C.Unit Group(int id, bool failed)
        {
            var group = new C.Unit("imp" + id) { Failed = failed, Rows = 1 };
            group.Lines.Add((id, "parent", "10"));
            return group;
        }

        total.Close(Group(1, failed: false), []);
        total.Close(Group(2, failed: true), []);

        Assert.Equal([(1, "parent", "10")], total.Lines);
        Assert.Equal(1, total.Refused);
    }

    private static PEMS.UI.Abstractions.TranslatableText TranslatableTextOf(string en, string fa) => PEMS.UI.Abstractions.TranslatableText.Of(("en", en), ("fa", fa));
}
