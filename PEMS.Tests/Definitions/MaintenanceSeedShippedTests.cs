using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1, e13): the shipped rows of four maintenance code lists (failure cause, effect and consequence, strategy type) are seed lists of the module <c>maintenance</c> over
/// their models, in place of four deleted C# seeders. The seeders added a row when its code was missing and never changed a stored one: the lists say the same with <c>addMissing</c>.
/// </summary>
public sealed class MaintenanceSeedShippedTests
{
    private static readonly (string List, string Model, int Rows, string Code)[] Shipped =
    [
        ("maintenance-failure-causes", "maintenance.failure-cause", 18, "NORMAL_WEAR"),
        ("maintenance-failure-effects", "maintenance.failure-effect", 9, "LOSS_OF_FUNCTION"),
        ("maintenance-failure-consequences", "maintenance.failure-consequence", 6, "SAFETY"),
        ("maintenance-strategy-types", "maintenance.strategy-type", 10, "RCM"),
    ];

    [Fact]
    public void Each_list_passes_the_reference_data_check_and_names_fields_of_its_model()
    {
        foreach (var (key, model, count, code) in Shipped)
        {
            var list = ShippedDefinitions.Payload("reference-data", key);
            Assert.Empty(new ReferenceDataKind().Validate(list.ToJsonString(), new DefinitionLimits()));
            Assert.Equal(model, list["recordType"]!.GetValue<string>());
            Assert.Equal("code", Assert.Single(list["addMissing"]!.AsArray())!.GetValue<string>());
            var rows = list["rows"]!.AsArray().Select(r => (JsonObject)r!["values"]!).ToList();
            Assert.Equal(count, rows.Count);
            Assert.Contains(rows, r => r["code"]!.GetValue<string>() == code);
            Assert.Equal(count, rows.Select(r => r["code"]!.GetValue<string>()).Distinct(StringComparer.OrdinalIgnoreCase).Count());

            var parts = model.Split('.');
            var type = ModelRecords.Parse(parts[0], parts[1], ShippedDefinitions.Payload("model", model).ToJsonString());
            foreach (var name in rows.SelectMany(r => r.Select(v => v.Key)).Concat(((JsonObject)list["defaults"]!).Select(d => d.Key)).Distinct())
                Assert.NotNull(type.Field(name));
            var module = ShippedDefinitions.ContainerPayload("module", "maintenance");
            Assert.Contains(model, (module["contents"]?["models"] ?? module["models"])!.AsArray().Select(m => m!.GetValue<string>()));
        }
    }

    [Fact]
    public void A_stored_code_is_left_as_it_is_and_only_the_missing_rows_are_added()
    {
        var list = ShippedDefinitions.Payload("reference-data", "maintenance-failure-effects");
        var shipped = list["rows"]!.AsArray().Select(r => new ShippedRow(r!["key"]!.GetValue<string>(), DataOwners.Platform,
            ((JsonObject)r["values"]!).ToDictionary(v => v.Key, v => (string?)v.Value!.ToString()))).ToList();
        var stored = new[] { new Dictionary<string, object?> { ["code"] = "LEAKAGE" } };
        var missing = RecordReferenceDataApplier.MissingRows(["code"], stored, shipped);
        Assert.Equal(shipped.Count - 1, missing.Count);
        Assert.DoesNotContain(missing, r => r.Key == "LEAKAGE");
    }

    [Fact]
    public async Task The_rows_reach_an_entity_context_once_with_the_values_the_seeders_gave()
    {
        var db = PemsDbContextFactory.CreateInMemory(nameof(The_rows_reach_an_entity_context_once_with_the_values_the_seeders_gave));
        var lists = Shipped.Select(s => s.List).ToArray();
        await ShippedSeedRows.ApplyAsync(db, lists);
        await ShippedSeedRows.ApplyAsync(db, lists);
        Assert.Equal(18, await db.FailureCauses.CountAsync());
        Assert.Equal(9, await db.FailureEffects.CountAsync());
        Assert.Equal(10, await db.MaintenanceStrategyTypes.CountAsync());
        var none = await db.FailureConsequences.SingleAsync(c => c.Code == "NONE");
        Assert.Equal(("None / Negligible", "NONE", 60, true, true), (none.Name, none.Category, none.DisplayOrder, none.IsSystemDefault, none.IsActive));
    }
}
