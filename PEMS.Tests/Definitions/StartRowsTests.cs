using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>The rows the product ships, all lists at once (SCRUM-1542): they reach an empty database completely, name only rows and fields that exist, and a second start changes nothing.</summary>
public sealed class StartRowsTests
{
    [Fact]
    public async Task Every_list_of_a_table_arrives_with_its_links_and_a_second_start_changes_nothing()
    {
        await using var db = PemsDbContextFactory.CreateInMemory("start-rows-" + Guid.NewGuid());
        var wrong = new List<string>();
        await ModelRows();   // the model lists the table lists name

        foreach (var list in ReferenceDataCatalog.ListKeys)
        {
            var first = await ReferenceDataCatalog.ApplyAsync(db, list);
            if (first.Inserted + first.Updated + first.Adopted == 0) wrong.Add($"{list}: nothing arrives");
            wrong.AddRange(first.Unresolved.Select(row => $"{list}: {row}"));
        }

        await ModelRows();
        Assert.False(db.ChangeTracker.HasChanges());
        foreach (var list in ReferenceDataCatalog.ListKeys)
        {
            var again = await ReferenceDataCatalog.ApplyAsync(db, list);
            if ((again.Inserted, again.Updated, again.Adopted, again.Retired) != (0, 0, 0, 0)) wrong.Add($"{list}: a second start changes rows ({again})");
        }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));

        Task ModelRows() => ShippedSeedRows.ApplyAsync(db, "maintenance-strategy-types", "maintenance-failure-causes", "maintenance-failure-effects",
            "maintenance-failure-consequences");
    }

    [Fact]
    public void Every_list_of_a_model_names_fields_of_its_model_and_no_row_twice()
    {
        var wrong = new List<string>();
        var checkedLists = 0;
        foreach (var file in ShippedDefinitions.All("reference-data"))
        {
            foreach (var problem in new ReferenceDataPart().Validate(file.Payload.ToJsonString(), new DefinitionLimits())) wrong.Add($"{file.Key}: {problem.Pointer} {problem.Message}");
            var payload = file.Payload;
            foreach (var list in payload["lists"] is JsonArray lists ? lists.OfType<JsonObject>() : [payload])
            {
                if ((string?)list["model"] is not { } model) continue;
                checkedLists++;
                var parts = model.Split('.');
                var type = ModelRecords.Parse(parts[0], parts[1], ShippedDefinitions.Payload("model", model).ToJsonString());
                var rows = (list["rows"] as JsonArray ?? []).OfType<JsonObject>().Select(r => r["values"] as JsonObject ?? []).ToList();
                wrong.AddRange(rows.SelectMany(r => r).Concat(list["defaults"] as JsonObject ?? []).Select(v => v.Key).Distinct()
                    .Where(name => type.Field(name) is null).Select(name => $"{file.Key}: {model} has no field {name}"));
                if (list["addMissing"] is JsonArray same)
                    wrong.AddRange(rows.GroupBy(r => string.Join('|', same.Select(f => r[(string)f!]?.ToJsonString() ?? "")), StringComparer.OrdinalIgnoreCase)
                        .Where(g => g.Count() > 1).Select(g => $"{file.Key}: {g.Key} stands twice"));
            }
        }
        Assert.True(checkedLists > 100, $"only {checkedLists} lists of a model were found");
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }
}
