using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using PEMS.Tests.TestSupport;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;
using Xunit;
using C = PEMS.Web.Definitions.StagedImportClassifier;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1350 (e13): the workbooks of strategies and of tag assignments are the imports <c>strategy-import</c> and <c>strategy-assignment-import</c> of the SHIPPED models
/// maintenance.strategy and maintenance.strategy-assignment on the generic staged import; the import service, its operations and its preview kinds are deleted. Their commit posts the rows
/// to the actions of the pages (strategy-create, strategy-assign), so the rules, the history and the texts are the ones of a form. Spec tests on the shipped profiles, no database.
/// </summary>
public sealed class StrategyImportShippedTests
{
    private const string Strategies = "strategy-import", Assignments = "strategy-assignment-import";
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en");

    private static JsonObject Profile(string key) => (JsonObject)ShippedDefinitions.Payload("action", key + "-stage")["parameters"]!;

    private static RecordType Type(string slug) => ModelRecords.Parse("maintenance", slug, ShippedDefinitions.Payload("model", "maintenance." + slug));

    [Theory]
    [InlineData(Strategies, "maintenance.strategy", "MaintenanceStrategy.Create", "strategy-create")]
    [InlineData(Assignments, "maintenance.strategy-assignment", "MaintenanceStrategy.Approve", "strategy-assign")]
    public void The_shipped_import_is_valid_has_its_parts_and_keeps_the_right_of_the_old_operation(string key, string model, string permission, string action)
    {
        var profile = Profile(key);
        Assert.Empty(new StagedImportStageAction(null!, null!).ValidateParameters(profile));
        Assert.Equal(model, (string?)profile["recordType"]);
        Assert.Equal(action, StagedImportRuns.ActionOf(profile)!.Key);
        Assert.Equal(permission, (string?)ShippedDefinitions.Payload("action", action)["permission"]);
        foreach (var gate in new[] { "stage", "commit", "discard", "reject" }) Assert.Equal(permission, (string?)profile["permissions"]![gate]);
        foreach (var verb in new[] { "commit", "discard", "reject", "errors", "template", "row-include", "row-exclude" }) Assert.True(ShippedDefinitions.Exists("action", $"{key}-{verb}"), verb);
        foreach (var form in new[] { "commit", "discard", "reject" }) Assert.True(ShippedDefinitions.Exists("form", $"{key}-{form}"), form);
        Assert.True(ShippedDefinitions.Exists("data-source", key + "-batches-grid"));
        Assert.Equal(model, (string?)ShippedDefinitions.Payload("data-source", key + "-batches-grid")["parameters"]!["where"]!["target-record-type"]);
    }

    [Theory]
    [InlineData("strategy-import-strategies", "strategy-import-stage")]
    [InlineData("strategy-import-assignments", "strategy-assignment-import-stage")]
    public void The_upload_forms_of_the_page_stage_the_file(string form, string action)
        => Assert.Equal(action, (string?)ShippedDefinitions.Payload("form", form)["actionKey"]);

    [Theory]
    [InlineData(Strategies, "EquipmentClassCode", "ReviewDate", "PUMP_CENT", 23)]
    [InlineData(Assignments, "StrategyId", "Tag", "", 5)]
    public void The_template_has_the_columns_and_the_example_of_the_old_one(string key, string first, string last, string example, int columns)
    {
        using var wb = new XLWorkbook(new MemoryStream(StagedImportFiles.Template(Profile(key))!));
        var ws = Assert.Single(wb.Worksheets);
        Assert.Equal(first, ws.Cell(1, 1).GetString());
        Assert.Equal((last, columns), (ws.Row(1).LastCellUsed()!.GetString(), ws.Row(1).LastCellUsed()!.Address.ColumnNumber));
        Assert.Equal(example, ws.Cell(2, 1).GetString());
    }

    private static C.SourceRow Row(int number, params (string Field, string? Text)[] cells) => new("Export", number, cells.ToDictionary(c => c.Field, c => c.Text));

    private static (string Field, string? Text)[] Strategy(string cls, string mode, string type, string frequency = "ماهانه")
        => [("equipment-class", cls), ("failure-mode", mode), ("strategy-type", type), ("consequence-category", "عملیاتی"), ("is-hidden-failure", "0"),
            ("justification", RcmTestFactory.GoodJustification), ("frequency", frequency)];

    private static IReadOnlyList<C.ClassifiedRow> Classify(int classId, int modeId, params C.SourceRow[] rows)
        => C.Classify(Type("strategy"), Profile(Strategies), rows, new C.Data(null, new Dictionary<string, IReadOnlyList<C.LookupCandidate>>
        {
            ["equipment-class"] = [new(classId, "PUMP_T", "Pump")], ["failure-mode"] = [new(modeId, "PUMP_T_LEAK", "Leak")], ["owner-discipline"] = [new(3, "ME", "Mechanical")],
        })).Rows;

    [Fact]
    public void Codes_and_old_labels_are_read_an_unknown_code_is_rejected_and_a_repeat_in_the_file_too()
    {
        var rows = Classify(5, 6, Row(2, Strategy("pump_t", "PUMP_T_LEAK", "run-to-failure")), Row(3, Strategy("NOPE", "PUMP_T_LEAK", "PM")), Row(4, Strategy("PUMP_T", "NOPE", "PM")),
            Row(5, Strategy("PUMP_T", "PUMP_T_LEAK", "Run to Failure")), Row(6, [.. Strategy("PUMP_T", "PUMP_T_LEAK", "پیشگیرانه"), ("owner-discipline", "NOPE")]), Row(7, Strategy("", "PUMP_T_LEAK", "PM")));

        Assert.Equal(["Accepted", "Rejected", "Rejected", "Rejected", "Rejected", "Rejected"], rows.Select(r => r.Status));
        var first = rows[0].Values;
        Assert.Equal((5, 6), (Convert.ToInt32(first["equipment-class"], CultureInfo.InvariantCulture), Convert.ToInt32(first["failure-mode"], CultureInfo.InvariantCulture)));
        Assert.Equal(("RunToFailure", "Operational", "Monthly"), ((string?)first["strategy-type"], (string?)first["consequence-category"], (string?)first["frequency"]));
        Assert.Equal(false, first["is-hidden-failure"]);
    }

    [Fact]
    public async Task The_values_the_commit_posts_make_the_strategy_the_form_makes()
    {
        var env = await RcmTestFactory.CreateEnvAsync("Import_" + nameof(The_values_the_commit_posts_make_the_strategy_the_form_makes));
        var (classId, modeId) = await RcmTestFactory.SeedCatalogAsync(env.Ctx);
        var row = Classify(classId, modeId, Row(2, [.. Strategy("PUMP_T", "PUMP_T_LEAK", "CBM"), ("cbm-parameter", "Vibration"), ("alarm-threshold", "7.1"), ("pf-interval-days", "60"), ("title", "Vibration route")]))[0];
        var payload = (JsonObject)JsonNode.Parse(JsonSerializer.Serialize(StagedImportCommit.PayloadOf(row), PemsJson.Options))!;   // as the staged row keeps it

        var posted = StagedImportRuns.Posted(StagedImportRuns.ActionOf(Profile(Strategies))!, [payload]);
        Assert.Null(await env.RunAsync("strategy-create", RcmTestFactory.Actor(7), [.. posted.Select(p => (p.Key, (object?)p.Value))]));

        var made = await env.Ctx.Set<MaintenanceStrategy>().AsNoTracking().SingleAsync();
        Assert.Equal((classId, modeId, "CBM", "Operational", "Monthly"), (made.EquipmentClassId, made.FailureModeId, made.StrategyType, made.ConsequenceCategory, made.Frequency));
        Assert.Equal(("Vibration", 7.1m, 60, "Vibration route", "Draft"), (made.CbmParameter, made.AlarmThreshold, made.PfIntervalDays, made.Title, made.Status));
        Assert.False(made.IsHiddenFailure);
    }

    private static readonly List<Dictionary<string, object?>> Usable =
    [
        new() { ["id"] = 11, ["classCode"] = "PUMP_T", ["modeCode"] = "LEAK", ["strategyType"] = "Preventive" },
        new() { ["id"] = 12, ["classCode"] = "PUMP_T", ["modeCode"] = "LEAK", ["strategyType"] = "CBM" }, new() { ["id"] = 13, ["classCode"] = "PUMP_T", ["modeCode"] = "LEAK", ["strategyType"] = "CBM" },
    ];

    [Theory]
    [InlineData("11", null, null, null, "11", null)]
    [InlineData("99", "PUMP_T", "LEAK", "PM", null, "Only an approved or active strategy can be used.")]
    [InlineData("P-9", null, null, null, null, "StrategyId is not a valid number.")]
    [InlineData(null, "PUMP_T", "LEAK", "پیشگیرانه", "11", null)]
    [InlineData(null, "PUMP_T", "WEAR", "PM", null, "Only an approved or active strategy can be used.")]
    [InlineData(null, "PUMP_T", "LEAK", "cbm", null, "More than one approved strategy matches; use StrategyId.")]
    [InlineData(null, "PUMP_T", null, "PM", null, "Provide StrategyId, or class code + failure mode code + type.")]
    public void The_strategy_of_a_line_is_its_id_or_its_codes(string? id, string? cls, string? mode, string? type, string? found, string? text)
    {
        var profile = Profile(Assignments);
        var cells = new Dictionary<string, string?> { ["strategy-id"] = id, ["class-code"] = cls, ["mode-code"] = mode, ["strategy-type"] = type };

        var (value, problem) = StagedImportRuns.Found((JsonObject)profile["find"]!["strategy"]!, name => C.CellText(profile, name, cells.GetValueOrDefault(name)), Usable);

        Assert.Equal((found, text), (value, problem?.Resolve(En)));
    }

    [Theory]
    [InlineData(true, "None", null)]
    [InlineData(true, "AlreadyAssigned", "Tag P-1 is already assigned to this strategy.")]
    [InlineData(true, "ConflictingStrategy", "Tag P-1 already has another strategy for the same failure mode.")]
    [InlineData(true, "CriticalityBlocks", "Tag P-1 is class A; run-to-failure and corrective strategies are not allowed.")]
    [InlineData(false, "None", "Tag P-1 is outside the equipment class of this strategy.")]
    public void The_review_says_before_the_commit_why_a_tag_will_not_receive_the_strategy(bool inScope, string conflict, string? text)
    {
        var check = (JsonObject)Assert.Single((JsonArray)Profile(Assignments)["check"]!)!;
        var row = new Dictionary<string, object?> { ["tagNumber"] = "P-1", ["inScope"] = inScope, ["conflict"] = conflict };
        Assert.Equal(text, StagedImportRuns.Refused(check, row, new Dictionary<string, object?>())?.Resolve(En));
    }

    [Fact]
    public void The_tags_of_one_strategy_are_assigned_together()
    {
        var profile = Profile(Assignments);
        Assert.Equal(("group", "strategy"), ((string?)profile["commit"]!["mode"], (string?)profile["commit"]!["groupBy"]));
        var posted = StagedImportRuns.Posted(StagedImportRuns.ActionOf(profile)!, [(JsonObject)JsonNode.Parse("""{ "strategy": 11, "equipment": 1 }""")!, (JsonObject)JsonNode.Parse("""{ "strategy": 11, "equipment": 2 }""")!]);
        Assert.Equal(("11", "1,2"), (posted["strategyId"], posted["ids"]));
    }
}
