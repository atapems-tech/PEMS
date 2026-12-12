using System.Text.Json.Nodes;
using PEMS.Application.Grids;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1310, heavy: on SQL Server a staged batch and its rows are read through the record grid only by the holders of the profile's stage permission and by SystemAdmin; a Viewer reads
/// none (the data sources refuse). Written with the item, run after R17 (the runner leaves SQL classes out of the light tiers). Synthetic rows only.
/// </summary>
public sealed class StagedImportReadGateSqlTests
{
    private const string Tool = """
        { "titleField": "name",
          "fields": [
            { "name": "tag", "type": "text", "maxLength": 40, "title": { "fa": "برچسب", "en": "Tag" } },
            { "name": "name", "type": "text", "maxLength": 100, "required": true, "title": { "fa": "نام", "en": "Name" } } ] }
        """;

    private const string StagePermission = "QA.Import";

    [Fact]
    public async Task Only_the_holder_of_the_stage_permission_and_SystemAdmin_read_a_batch_and_its_rows()
    {
        await using var h = await StagedImportSqlHarness.StartAsync(Tool);
        // the tester stages; the importer holds the stage permission only; the viewer holds nothing
        h.May = (permission, roles) => permission is null || roles.Contains("Tester") || (permission == StagePermission && roles.Contains("Importer"));
        var key = h.Target + "-stage";
        var p = h.Profile($$""" "profile": "{{key}}", "columns": { "Tag": "tag", "Name": "name" }, "identityKey": ["tag"], "permissions": { "stage": "{{StagePermission}}" } """);
        h.PublishStage(key, p);
        var batch = await h.StageAsync(p, "Tag,Name\nT1,One\nT2,Two\n");

        Assert.Equal((1, 2), (await CountAsync(h, ["Importer"], batch), await RowsAsync(h, ["Importer"], batch)));
        Assert.Equal((1, 2), (await CountAsync(h, ["SystemAdmin"], batch), await RowsAsync(h, ["SystemAdmin"], batch)));

        var grid = new RecordGridProvider(h.Scopes);
        Assert.False(await grid.MayAsync(Request(["Viewer"], StagedImportStageAction.BatchRecordType, "id", batch), CancellationToken.None));
        Assert.False(await grid.MayAsync(Request(["Viewer"], StagedImportStageAction.RowRecordType, "batchId", batch), CancellationToken.None));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => grid.QueryAsync(Request(["Viewer"], StagedImportStageAction.RowRecordType, "batchId", batch), CancellationToken.None));
    }

    [Fact]
    public async Task A_batch_of_another_profile_is_not_read_by_the_holder_of_this_one()
    {
        await using var h = await StagedImportSqlHarness.StartAsync(Tool);
        h.May = (permission, roles) => permission is null || roles.Contains("Tester") || (permission == StagePermission && roles.Contains("Importer"));
        var mine = h.Target + "-stage";
        var other = h.Target + "-other";
        var p = h.Profile($$""" "profile": "{{mine}}", "columns": { "Tag": "tag", "Name": "name" }, "identityKey": ["tag"], "permissions": { "stage": "{{StagePermission}}" } """);
        var q = h.Profile($$""" "profile": "{{other}}", "columns": { "Tag": "tag", "Name": "name" }, "identityKey": ["tag"], "permissions": { "stage": "QA.Other" } """);
        h.PublishStage(mine, p);
        h.PublishStage(other, q);
        var foreign = await h.StageAsync(q, "Tag,Name\nT9,Nine\n");

        Assert.Equal((0, 0), (await CountAsync(h, ["Importer"], foreign), await RowsAsync(h, ["Importer"], foreign)));
        Assert.Equal((1, 1), (await CountAsync(h, ["SystemAdmin"], foreign), await RowsAsync(h, ["SystemAdmin"], foreign)));
    }

    private static GridDataRequest Request(string[] roles, string recordType, string field, string batch)
        => new(new GridRequest(1, 50, [], [], null), "en", roles, "reader", new Dictionary<string, string?>
        {
            ["recordType"] = recordType,
            ["fields"] = field == "id" ? """["fileName"]""" : """["rowNumber"]""",
            ["where"] = new JsonObject { [field] = int.Parse(batch, System.Globalization.CultureInfo.InvariantCulture) }.ToJsonString(),
        });

    /// <summary>How many rows of the batch table the roles read for <paramref name="batch"/> (the record grid with the row access of the read).</summary>
    private static async Task<int> CountAsync(StagedImportSqlHarness h, string[] roles, string batch)
        => (await new RecordGridProvider(h.Scopes).QueryAsync(Request(roles, StagedImportStageAction.BatchRecordType, "id", batch), CancellationToken.None)).Total;

    /// <summary>How many staged rows of <paramref name="batch"/> the roles read.</summary>
    private static async Task<int> RowsAsync(StagedImportSqlHarness h, string[] roles, string batch)
        => (await new RecordGridProvider(h.Scopes).QueryAsync(Request(roles, StagedImportStageAction.RowRecordType, "batchId", batch), CancellationToken.None)).Total;
}
