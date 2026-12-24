using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1350: the CMMS readiness pages are pipelines over the equipment register, the ratings, the strategies with their assignments and the maintenance plans (the operations
/// CmmsReadiness.Totals, ClassBacklog and Equipment and their service are deleted). What the operations answered, on the shipped sources over the in-memory tables.
/// </summary>
public sealed class CmmsReadinessShippedTests
{
    private const string Right = "MaintenanceMasterData.View";

    private static PEMSDbContext Db(string name) => PemsDbContextFactory.CreateInMemory("CmmsReady_" + name);

    private static async Task<int> ClassAsync(PEMSDbContext db, string code, bool active = true)
    {
        var row = new EquipmentClass { Code = code, Name = "Class " + code, IsActive = active };
        db.EquipmentClasses.Add(row);
        await db.SaveChangesAsync();
        return row.EquipmentClassId;
    }

    private static async Task<int> EquipmentAsync(PEMSDbContext db, string tag, int? classId, bool active = true)
    {
        var row = new Equipment { TagNumber = tag, Name = tag, EquipmentType = "Pump", IsActive = active, EquipmentClassId = classId };
        db.Equipments.Add(row);
        await db.SaveChangesAsync();
        return row.EquipmentId;
    }

    private static async Task<int> StrategyAsync(PEMSDbContext db, int? equipmentId, bool active = true)
    {
        var row = new MaintenanceStrategy { EquipmentId = equipmentId, StrategyType = "Preventive", IsActive = active };
        db.MaintenanceStrategies.Add(row);
        await db.SaveChangesAsync();
        return row.MaintenanceStrategyId;
    }

    private static async Task PlanAsync(PEMSDbContext db, int equipmentId, int strategyId, bool linked, string number = "MP-1")
    {
        int? jobPlanId = null;
        if (linked)
        {
            var jobPlan = new JobPlan { JobPlanNumber = "JP-" + number, Title = "Test", IsActive = true };
            db.JobPlans.Add(jobPlan);
            await db.SaveChangesAsync();
            jobPlanId = jobPlan.JobPlanId;
        }
        db.MaintenancePlans.Add(new MaintenancePlan { EquipmentId = equipmentId, MaintenanceStrategyId = strategyId, PlanNumber = number, Title = "Test Plan", TriggerType = "Calendar", JobPlanId = jobPlanId, IsActive = true });
        await db.SaveChangesAsync();
    }

    private static async Task RateAsync(PEMSDbContext db, int equipmentId)
    {
        db.EquipmentCriticalities.Add(new EquipmentCriticality { EquipmentId = equipmentId, CriticalityClass = "B", IsActive = true });
        await db.SaveChangesAsync();
    }

    private static List<Dictionary<string, object?>> Read(PEMSDbContext db, string source, Dictionary<string, List<Dictionary<string, object?>>>? byHand = null)
        => InMemoryRecordSteps.Rows(db, source, new Dictionary<string, string?>(), byHand);

    private static int Number(Dictionary<string, object?> row, string column) => Convert.ToInt32(row[column], CultureInfo.InvariantCulture);
    private static Dictionary<string, object?> Totals(PEMSDbContext db) => Assert.Single(Read(db, "cmms-readiness-totals"));

    /// <summary>What is defined per class, by hand: the shipped pipeline class-item-totals reads link lists (its own test is ReliabilityShippedTests).</summary>
    private static Dictionary<string, List<Dictionary<string, object?>>> Defined(params (int ClassId, int PmTemplates, int FailureModes, int JobPlans)[] classes)
        => new() { ["class-item-totals"] = classes.Select(c => ShippedRows.Row(("forClass", c.ClassId), ("pmTemplates", c.PmTemplates), ("failureModes", c.FailureModes), ("jobPlans", c.JobPlans))).ToList() };

    [Fact]
    public async Task Without_equipment_every_total_is_zero_in_one_row()
    {
        var db = Db(nameof(Without_equipment_every_total_is_zero_in_one_row));
        await ClassAsync(db, "A");
        var totals = Totals(db);
        Assert.Equal(1, Number(totals, "id"));
        foreach (var column in totals.Keys.Where(k => k != "id")) Assert.Equal(0, Number(totals, column));
        Assert.Equal(10, totals.Count);
    }

    [Fact]
    public async Task Equipment_without_a_class_is_counted_apart_and_an_inactive_one_not_at_all()
    {
        var db = Db(nameof(Equipment_without_a_class_is_counted_apart_and_an_inactive_one_not_at_all));
        var classId = await ClassAsync(db, "A");
        await EquipmentAsync(db, "EQ-1", classId);
        await EquipmentAsync(db, "EQ-2", null);
        await EquipmentAsync(db, "EQ-3", classId, active: false);
        var totals = Totals(db);
        Assert.Equal((2, 1, 1), (Number(totals, "totalActiveEquipment"), Number(totals, "classifiedEquipment"), Number(totals, "unclassifiedEquipment")));
    }

    [Fact]
    public async Task Ready_for_execution_needs_all_five()
    {
        var db = Db(nameof(Ready_for_execution_needs_all_five));
        var equipmentId = await EquipmentAsync(db, "EQ-1", await ClassAsync(db, "A"));
        Assert.Equal(0, Number(Totals(db), "executionReadyEquipment"));
        await RateAsync(db, equipmentId);
        var strategyId = await StrategyAsync(db, equipmentId);
        Assert.Equal(0, Number(Totals(db), "executionReadyEquipment"));
        await PlanAsync(db, equipmentId, strategyId, linked: true);
        var totals = Totals(db);
        Assert.Equal((1, 1, 1), (Number(totals, "executionReadyEquipment"), Number(totals, "jobPlanReadyEquipment"), Number(totals, "safetyReadyEquipment")));
        var row = Assert.Single(Read(db, "cmms-readiness-equipment-grid"));
        Assert.True((bool)row["executionReady"]!);
        Assert.All(new[] { "classification", "criticality", "strategy", "pmPlan", "jobPlan", "safety" }, column => Assert.Equal("READY", (string?)row[column]));
        Assert.Equal(("EQ-1", "Class A", equipmentId), ((string?)row["tagNumber"], (string?)row["equipmentClassName"], Number(row, "equipmentId")));
    }

    [Fact]
    public async Task An_assignment_counts_while_it_and_its_strategy_are_active()
    {
        var db = Db(nameof(An_assignment_counts_while_it_and_its_strategy_are_active));
        var classId = await ClassAsync(db, "A");
        var (one, two, three) = (await EquipmentAsync(db, "EQ-1", classId), await EquipmentAsync(db, "EQ-2", classId), await EquipmentAsync(db, "EQ-3", classId));
        var (live, gone) = (await StrategyAsync(db, null), await StrategyAsync(db, null, active: false));
        db.MaintenanceStrategyAssignments.AddRange(
            new MaintenanceStrategyAssignment { MaintenanceStrategyId = live, EquipmentId = one, Status = "Active", IsActive = true },
            new MaintenanceStrategyAssignment { MaintenanceStrategyId = gone, EquipmentId = two, Status = "Active", IsActive = true },
            new MaintenanceStrategyAssignment { MaintenanceStrategyId = live, EquipmentId = three, Status = "Superseded", IsActive = true });
        await db.SaveChangesAsync();
        Assert.Equal(1, Number(Totals(db), "strategyReadyEquipment"));
        Assert.Equal(["READY", "NOT_READY", "NOT_READY"], Read(db, "cmms-readiness-equipment-grid").Select(r => (string?)r["strategy"]));
    }

    [Fact]
    public async Task A_plan_without_a_job_plan_blocks_and_no_plan_asks_nothing()
    {
        var db = Db(nameof(A_plan_without_a_job_plan_blocks_and_no_plan_asks_nothing));
        var classId = await ClassAsync(db, "A");
        await EquipmentAsync(db, "EQ-2", null);
        var equipmentId = await EquipmentAsync(db, "EQ-1", classId);
        await PlanAsync(db, equipmentId, await StrategyAsync(db, equipmentId), linked: false);
        var totals = Totals(db);
        Assert.Equal((1, 0, 0), (Number(totals, "pmPlanReadyEquipment"), Number(totals, "jobPlanReadyEquipment"), Number(totals, "executionReadyEquipment")));
        var rows = Read(db, "cmms-readiness-equipment-grid");   // by tag
        Assert.Equal(("EQ-1", "READY", "MISSING_MASTER_DATA", "BLOCKED_BY_SAFETY"), ((string?)rows[0]["tagNumber"], (string?)rows[0]["pmPlan"], (string?)rows[0]["jobPlan"], (string?)rows[0]["safety"]));
        Assert.Equal(("EQ-2", "NOT_READY", "NOT_APPLICABLE", "NOT_APPLICABLE"), ((string?)rows[1]["tagNumber"], (string?)rows[1]["pmPlan"], (string?)rows[1]["jobPlan"], (string?)rows[1]["safety"]));
        Assert.Equal(("NOT_READY", "", false), ((string?)rows[1]["classification"], (string?)rows[1]["equipmentClassName"], (bool)rows[1]["executionReady"]!));
        await PlanAsync(db, equipmentId, (await StrategyAsync(db, equipmentId)), linked: true, number: "MP-2");   // one linked plan is enough
        Assert.Equal("READY", (string?)Read(db, "cmms-readiness-equipment-grid")[0]["jobPlan"]);
    }

    [Fact]
    public async Task The_backlog_puts_a_class_with_a_basis_first_and_names_what_is_missing()
    {
        var db = Db(nameof(The_backlog_puts_a_class_with_a_basis_first_and_names_what_is_missing));
        var (with, without, retired) = (await ClassAsync(db, "WITH"), await ClassAsync(db, "WITHOUT"), await ClassAsync(db, "OLD", active: false));
        await ClassAsync(db, "EMPTY");   // no equipment: not in the backlog
        await EquipmentAsync(db, "R-1", retired);
        for (var i = 0; i < 2; i++) await EquipmentAsync(db, "W-" + i, with);
        for (var i = 0; i < 20; i++) await EquipmentAsync(db, "N-" + i, without);
        var rows = Read(db, "cmms-readiness-classes", Defined((with, 1, 0, 0)));
        Assert.Equal(["WITH", "WITHOUT"], rows.Select(r => (string?)r["code"]));
        Assert.Equal((2, 20), (Number(rows[0], "equipmentCount"), Number(rows[1], "equipmentCount")));
        Assert.Equal("CRITICALITY ASSESSMENT REQUIRED; STRATEGY_REQUIRED - defensible basis exists but no MaintenanceStrategy created yet; JOB_PLAN_REQUIRED", (string?)rows[0]["missing"]);
        Assert.Equal("CRITICALITY ASSESSMENT REQUIRED; No defensible basis yet (no PM Template or Failure Mode defined for this class); JOB_PLAN_REQUIRED", (string?)rows[1]["missing"]);
    }

    [Fact]
    public async Task A_class_that_lacks_nothing_shows_no_text()
    {
        var db = Db(nameof(A_class_that_lacks_nothing_shows_no_text));
        var classId = await ClassAsync(db, "A");
        var equipmentId = await EquipmentAsync(db, "EQ-1", classId);
        await RateAsync(db, equipmentId);
        await PlanAsync(db, equipmentId, await StrategyAsync(db, equipmentId), linked: true);
        var row = Assert.Single(Read(db, "cmms-readiness-classes", Defined((classId, 0, 2, 1))));
        Assert.Equal("", (string?)row["missing"]);
        Assert.Equal((1, 1, 1, 1), (Number(row, "criticalityReadyCount"), Number(row, "strategyReadyCount"), Number(row, "pmPlanReadyCount"), Number(row, "executionReadyCount")));
    }

    [Theory]
    [InlineData("cmms-readiness-totals")]
    [InlineData("cmms-readiness-classes")]
    [InlineData("cmms-readiness-equipment-grid")]
    [InlineData("cmms-readiness-rows")]
    public void The_sources_keep_the_right_the_operations_checked(string key)
    {
        var source = ShippedDefinitions.Payload("data-source", key);
        Assert.Equal(("rows-pipeline", Right), ((string?)source["provider"], (string?)source["permission"]));
        Assert.Empty(new RowsPipelineProvider(null!).ValidateParameters((JsonObject)source["parameters"]!));
    }

    [Theory]
    [InlineData("cmms-readiness", "classes", "cmms-readiness-classes")]
    [InlineData("cmms-readiness-equipment", null, "cmms-readiness-equipment-grid")]
    public void The_grids_show_only_columns_their_source_selects(string page, string? grid, string source)
    {
        var selected = ((JsonArray)ShippedDefinitions.Payload("data-source", source)["parameters"]!["stages"]!).Select(s => s!["select"]).OfType<JsonObject>().Single();
        var payload = ShippedDefinitions.Payload("page", page);
        var inputs = grid is null ? (JsonObject)payload["args"]! : (JsonObject)((JsonArray)payload["regions"]!["content"]!).Single(c => (string?)c!["id"] == grid)!["inputs"]!;
        foreach (var column in ((JsonArray)inputs["columns"]!).Select(c => (string)c!["key"]!).Append((string)inputs["idField"]!)) Assert.True(selected.ContainsKey(column), column);
    }
}
