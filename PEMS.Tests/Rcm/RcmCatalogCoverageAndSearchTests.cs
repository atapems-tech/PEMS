using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Common;
using PEMS.Domain.Entities;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Rcm;

/// <summary>The coverage report, which counts assignments.</summary>
public class RcmCatalogCoverageAndSearchTests
{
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
        // an old strategy of one tag without an assignment does not count
        env.Ctx.Set<MaintenanceStrategy>().Add(new MaintenanceStrategy { EquipmentId = unrated.EquipmentId, StrategyType = "Preventive", Status = "Active", IsActive = true });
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

        (await env.Ctx.Set<MaintenanceStrategy>().SingleAsync()).Status = "Retired";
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
}
