using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Domain.Common;
using PEMS.Domain.Entities;
using PEMS.Persistence.Services;
using PEMS.Web.Functions.Maintenance;
using PEMS.Tests.TestSupport;
using PEMS.Web.Functions.Reliability;
using PEMS.Web.Functions.Workspace.SearchProviders;

namespace PEMS.Tests.Rcm;

/// <summary>کاتالوگ ISO 14224، گزارش پوشش بر پایه‌ی تخصیص، جستجوی تجهیز با خط‌تیره، و بررسی کلیدهای Resource دو فرهنگ.</summary>
public class RcmCatalogCoverageAndSearchTests
{
    // ---------- catalog ----------

    // ---------- coverage ----------

    [Fact]
    public async Task Coverage_IsAssignmentBased_ByCriticalityAndClass_AndListsUncoveredCriticalEquipment()
    {
        var env = await RcmTestFactory.CreateEnvAsync("Coverage");
        var (classId, modeId) = await RcmTestFactory.SeedCatalogAsync(env.Ctx);
        var id = await RcmTestFactory.CreateActiveStrategyAsync(env, classId, modeId);
        var coveredA = await RcmTestFactory.AddEquipmentAsync(env.Ctx, "COV-A", classId);
        var uncoveredA = await RcmTestFactory.AddEquipmentAsync(env.Ctx, "UNC-A", classId);
        var uncoveredB = await RcmTestFactory.AddEquipmentAsync(env.Ctx, "UNC-B", classId);
        var unrated = await RcmTestFactory.AddEquipmentAsync(env.Ctx, "UNR-1");
        await RcmTestFactory.AddCriticalityAsync(env.Ctx, coveredA.EquipmentId, "A");
        await RcmTestFactory.AddCriticalityAsync(env.Ctx, uncoveredA.EquipmentId, "A");
        await RcmTestFactory.AddCriticalityAsync(env.Ctx, uncoveredB.EquipmentId, "B");
        await env.AssignAsync(id, new[] { coveredA.EquipmentId }, RcmTestFactory.Actor(5));
        // استراتژی قدیمی تک‌تگی بدون تخصیص، پوشش حساب نمی‌شود (گزارش بر پایه‌ی تخصیص است)
        env.Ctx.MaintenanceStrategies.Add(new MaintenanceStrategy { EquipmentId = unrated.EquipmentId, StrategyType = "Preventive", Status = "Active", IsActive = true });
        await env.Ctx.SaveChangesAsync();

        List<Dictionary<string, object?>> Read(string source) => InMemoryRecordSteps.Rows(env.Ctx, source, new Dictionary<string, string?>());
        static int Number(Dictionary<string, object?> row, string column) => Convert.ToInt32(row[column], System.Globalization.CultureInfo.InvariantCulture);

        var figures = Assert.Single(Read("strategy-coverage-summary"));
        Assert.Equal((4, 1, 1, 1, 1), (Number(figures, "totalEquipment"), Number(figures, "coveredEquipment"), Number(figures, "unratedEquipment"), Number(figures, "unclassifiedEquipment"), Number(figures, "criticalWithoutStrategyTotal")));
        Assert.Equal((25d, 1, false), (Convert.ToDouble(figures["coveredPercent"], System.Globalization.CultureInfo.InvariantCulture), Number(figures, "id"), (bool)figures["allUnrated"]!));
        var ratings = Read("strategy-coverage-by-criticality");
        Assert.Equal(["A", "B", "Unrated"], ratings.Select(r => (string?)r["key"]));   // the unrated ones last
        Assert.Equal((2, 1, 1), (Number(ratings[0], "totalEquipment"), Number(ratings[0], "withApprovedStrategy"), Number(ratings[0], "withoutStrategy")));
        var classes = Read("strategy-coverage-by-class");
        Assert.Equal(["Test PUMP_T", ""], classes.Select(r => (string?)r["key"]));   // the class with the most uncovered equipment first
        Assert.Equal(33.3, Convert.ToDouble(classes[0]["coveragePercent"], System.Globalization.CultureInfo.InvariantCulture), 3);
        var open = Assert.Single(Read("strategy-uncovered-critical"));
        Assert.Equal(("UNC-A", "Test PUMP_T", "A"), ((string?)open["tag"], (string?)open["equipmentClassName"], (string?)open["criticalityClass"]));
    }

    [Fact]
    public async Task Coverage_CountsOnlyUsableStrategies_AndTheTagPageShowsThePlaceOfTheTag()
    {
        var env = await RcmTestFactory.CreateEnvAsync("CoverageUsable");
        var (classId, modeId) = await RcmTestFactory.SeedCatalogAsync(env.Ctx);
        var id = await RcmTestFactory.CreateActiveStrategyAsync(env, classId, modeId);
        var place = new FunctionalLocation { Code = "FL-1", Name = "One", Area = "North", Unit = "U1", IsActive = true };
        env.Ctx.Add(place);
        await env.Ctx.SaveChangesAsync();
        var tag = await RcmTestFactory.AddEquipmentAsync(env.Ctx, "TG-1", classId);
        tag.Area = "Old area"; tag.FunctionalLocationId = place.FunctionalLocationId;
        var bare = await RcmTestFactory.AddEquipmentAsync(env.Ctx, "TG-2");
        bare.Area = "South";
        await env.Ctx.SaveChangesAsync();
        await RcmTestFactory.AddCriticalityAsync(env.Ctx, tag.EquipmentId, "A");
        await env.AssignAsync(id, new[] { tag.EquipmentId }, RcmTestFactory.Actor(5));
        List<Dictionary<string, object?>> Read(string source, int? equipmentId = null)
            => InMemoryRecordSteps.Rows(env.Ctx, source, new Dictionary<string, string?> { ["equipmentId"] = equipmentId?.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        Assert.Empty(Read("strategy-uncovered-rows"));

        (await env.Ctx.MaintenanceStrategies.SingleAsync()).Status = "Retired";
        await env.Ctx.SaveChangesAsync();

        var open = Assert.Single(Read("strategy-uncovered-rows"));   // an assignment to a retired strategy covers nothing
        Assert.Equal(("TG-1", "North", "U1"), ((string?)open["tag"], (string?)open["area"], (string?)open["unit"]));
        var head = Assert.Single(Read("strategy-tag-identity", tag.EquipmentId));
        Assert.Equal(("TG-1", "Test PUMP_T", "North / U1", "A"), ((string?)head["tag"], (string?)head["equipmentClassName"], (string?)head["areaUnit"], (string?)head["criticalityClass"]));
        var second = Assert.Single(Read("strategy-tag-identity", bare.EquipmentId));
        Assert.Equal(("South", "Unrated"), ((string?)second["areaUnit"], (string?)second["criticalityClass"]));
        Assert.Empty(Read("strategy-tag-identity"));
    }

    [Fact]
    public void TheCoverageKeepsItsRight_AndItsFileIsAnExportOfTheSameRows()
    {
        foreach (var source in new[] { "strategy-coverage-summary", "strategy-coverage-by-criticality", "strategy-coverage-by-class", "strategy-uncovered-critical", "strategy-uncovered-rows", "strategy-tag-identity" })
        {
            Assert.Equal("MaintenanceStrategy.View", (string?)ShippedDefinitions.Payload("data-source", source)["permission"]);
            Assert.Empty(new PEMS.Web.Definitions.RowsPipelineProvider(null!).ValidateParameters((System.Text.Json.Nodes.JsonObject)ShippedDefinitions.Payload("data-source", source)["parameters"]!));
        }
        var export = ShippedDefinitions.Payload("action", "strategy-uncovered-csv");
        Assert.Equal(("file.export", "MaintenanceStrategy.View", "csv", "strategy-uncovered-rows"),
            ((string?)export["handler"], (string?)export["permission"], (string?)export["parameters"]!["format"], (string?)export["parameters"]!["dataSource"]));
        Assert.Equal(["Tag", "Name", "Class", "Area", "Unit", "Criticality"], ((System.Text.Json.Nodes.JsonArray)export["parameters"]!["columns"]!).Select(c => (string?)c!["header"]!["en"]));
        Assert.Contains("/a/strategy-uncovered-csv", ShippedDefinitions.Text("page", "strategy-coverage"));
    }

    [Fact]
    public async Task Coverage_ReadinessCounters_RecognizeAssignmentsAsStrategyCoverage()
    {
        var env = await RcmTestFactory.CreateEnvAsync("Readiness");
        var (classId, modeId) = await RcmTestFactory.SeedCatalogAsync(env.Ctx);
        var id = await RcmTestFactory.CreateActiveStrategyAsync(env, classId, modeId);
        var tag = await RcmTestFactory.AddEquipmentAsync(env.Ctx, "RD-1", classId);
        await env.AssignAsync(id, new[] { tag.EquipmentId }, RcmTestFactory.Actor(5));
        var intelligence = new EquipmentReadinessService(env.Ctx, new EquipmentClassCoverageService(env.Ctx));

        var summary = await intelligence.GetOperationalReadinessSummaryAsync();

        Assert.Equal(1, summary.StrategyReadyEquipment);
    }

    // ---------- equipment search (issue 22) ----------

    [Theory]
    [InlineData("FT-6001")]
    [InlineData("80-FT-6001")]
    [InlineData("FT 6001")]
    [InlineData("FT6001")]
    [InlineData("80.FT.6001")]
    [InlineData("6001")]
    public async Task EquipmentSearch_FindsHyphenatedTag_RegardlessOfSeparators(string query)
    {
        var ctx = PemsDbContextFactory.CreateInMemory("Rcm_Search_" + query.Length + query.GetHashCode());
        // طبق یادداشت InMemory: Include روی FK اجباری بدون ردیف والد، ردیف را بی‌صدا حذف می‌کند → Discipline واقعی Seed می‌شود
        var d = new Discipline { Code = "INST", Name = "Instrumentation", IsActive = true };
        ctx.Disciplines.Add(d);
        await ctx.SaveChangesAsync();
        ctx.Equipments.Add(new Equipment { TagNumber = "80-FT-6001", Name = "Flow transmitter", EquipmentType = "FT", DisciplineId = d.DisciplineId, IsActive = true });
        ctx.Equipments.Add(new Equipment { TagNumber = "80-PT-7002", Name = "Pressure transmitter", EquipmentType = "PT", DisciplineId = d.DisciplineId, IsActive = true });
        await ctx.SaveChangesAsync();

        var (items, total) = await new EquipmentSearchProvider(ctx).SearchAsync(query, 1, 10, null);

        Assert.Contains(items, i => i.Label == "80-FT-6001");
        Assert.DoesNotContain(items, i => i.Label == "80-PT-7002");
        Assert.True(total >= 1);
    }

    [Fact]
    public async Task EquipmentSearch_DoesNotPadResultsWithUnrelatedEquipment()
    {
        var ctx = PemsDbContextFactory.CreateInMemory("Rcm_Search_NoPad");
        var d = new Discipline { Code = "INST", Name = "Instrumentation", IsActive = true };
        ctx.Disciplines.Add(d);
        await ctx.SaveChangesAsync();
        for (var i = 0; i < 30; i++)
            ctx.Equipments.Add(new Equipment { TagNumber = $"80-AA-{i:0000}", Name = "Other " + i, EquipmentType = "AA", DisciplineId = d.DisciplineId, IsActive = true });
        ctx.Equipments.Add(new Equipment { TagNumber = "80-FT-6001", Name = "Flow transmitter", EquipmentType = "FT", DisciplineId = d.DisciplineId, IsActive = true });
        await ctx.SaveChangesAsync();

        var (items, _) = await new EquipmentSearchProvider(ctx).SearchAsync("FT-6001", 1, 10, null);

        Assert.Equal("80-FT-6001", Assert.Single(items).Label);
    }

    // ---------- scripts stay in sync with the code ----------

    [Fact]
    public void StandaloneDryRunSqlFile_IsIdenticalToTheEmbeddedConstant()
    {
        var file = File.ReadAllText(Path.Combine(RepoRoot(), "scripts", "rcm", "rcm-dry-run-report.sql")).ReplaceLineEndings("\n").Trim();
        var embedded = PEMS.Persistence.DataMigrations.RcmDataMigrationSql.DryRunReportSql.ReplaceLineEndings("\n").Trim();
        Assert.Equal(embedded, file);
    }

    // ---------- localization completeness (issue 24) ----------

    private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string sourceFile = "")
    {
        var dir = new DirectoryInfo(Path.GetDirectoryName(sourceFile)!);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "PEMS.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repo root (PEMS.slnx) not found.");
    }

    private static HashSet<string> ResxKeys(string file)
        => Regex.Matches(File.ReadAllText(file), "<data name=\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToHashSet();

    [Fact]
    public void EveryRcmResourceKeyUsedInCodeAndViews_ExistsInBothCultures()
    {
        var root = RepoRoot();
        var en = ResxKeys(Path.Combine(root, "PEMS.Web", "Resources", "SharedResource.resx"));
        var fa = ResxKeys(Path.Combine(root, "PEMS.Web", "Resources", "SharedResource.fa.resx"));

        var used = new HashSet<string>();
        foreach (var project in new[] { "PEMS.Web", "PEMS.Application", "PEMS.Persistence" })
        {
            var files = Directory.EnumerateFiles(Path.Combine(root, project), "*.*", SearchOption.AllDirectories)
                .Where(f => (f.EndsWith(".cs") || f.EndsWith(".cshtml")) && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                            && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") && !f.Contains("Migrations"));
            foreach (var f in files)
                foreach (Match m in Regex.Matches(File.ReadAllText(f), "\"((?:Rcm|Error)_[A-Za-z_]*[A-Za-z])\""))
                    used.Add(m.Groups[1].Value);
        }

        // کلیدهای خانواده‌ی پویا (Rcm_<Group>_<Code>) از روی کدهای واقعی تولید می‌شوند
        void Family(string group, IEnumerable<string> codes) { foreach (var c in codes) used.Add($"Rcm_{group}_{c}"); }
        Family("StrategyType", RcmCodes.StrategyType.All);
        Family("Consequence", RcmCodes.Consequence.All);
        Family("Frequency", RcmCodes.Frequency.All);
        Family("Trigger", RcmCodes.Trigger.All);
        Family("MeterType", RcmCodes.MeterType.All);
        Family("TaskType", RcmCodes.TaskType.All);
        Family("Source", RcmCodes.Source.All);
        Family("Status", RcmCodes.Status.All);
        Family("Criticality", new[] { "A", "B", "C", "Unrated" });
        Family("ScheduleMode", new[] { "Fixed", "Floating" });
        Family("OverrideStatus", new[] { "None", "Pending", "Approved", "Rejected" });
        Family("HistoryAction", new[] { "Created", "Edited", "Submitted", "Approved", "Rejected", "Activated", "NewVersion", "Superseded",
            "Retired", "Deactivated", "Assigned", "Unassigned", "OverrideRequested", "OverrideApproved", "OverrideRejected" });
        foreach (var c in new[] { "AlreadyAssigned", "ConflictingStrategy", "CriticalityBlocks", "ClassMismatch" })
        { used.Add("Rcm_Bulk_" + c); used.Add("Rcm_Err_Bulk_" + c); }
        used.Add("Rcm_Bulk_NotFound");

        used.RemoveWhere(k => k is "Rcm_Err_" or "Rcm_Bulk_");
        Assert.NotEmpty(used);
        var missingEn = used.Where(k => !en.Contains(k)).OrderBy(k => k).ToList();
        var missingFa = used.Where(k => !fa.Contains(k)).OrderBy(k => k).ToList();
        Assert.True(missingEn.Count == 0, "Missing in SharedResource.resx: " + string.Join(", ", missingEn));
        Assert.True(missingFa.Count == 0, "Missing in SharedResource.fa.resx: " + string.Join(", ", missingFa));
    }

    [Fact]
    public void RcmResources_HaveIdenticalKeySetsInBothCultures_AndPersianIsActuallyPersian()
    {
        var root = RepoRoot();
        var faText = File.ReadAllText(Path.Combine(root, "PEMS.Web", "Resources", "SharedResource.fa.resx"));
        var en = ResxKeys(Path.Combine(root, "PEMS.Web", "Resources", "SharedResource.resx")).Where(k => k.StartsWith("Rcm_") || k.StartsWith("Error_")).ToHashSet();
        var fa = ResxKeys(Path.Combine(root, "PEMS.Web", "Resources", "SharedResource.fa.resx")).Where(k => k.StartsWith("Rcm_") || k.StartsWith("Error_")).ToHashSet();

        Assert.Empty(en.Except(fa));
        Assert.Empty(fa.Except(en));

        // هر مقدار فارسی Rcm_Err_* باید حداقل یک حرف فارسی داشته باشد (نه کپی انگلیسی)
        foreach (Match m in Regex.Matches(faText, "<data name=\"(Rcm_Err_[^\"]+)\"[^>]*><value>([^<]*)</value>"))
            Assert.True(Regex.IsMatch(m.Groups[2].Value, "[؀-ۿ]"), m.Groups[1].Value);
    }
}
