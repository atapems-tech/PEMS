using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PEMS.Persistence.Migrations;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Deployment;

/// <summary>SCRUM-1386: the finished uploads of the old import pages stay as history of the staged import when the update drops their tables.</summary>
public sealed class OldUploadsMigrationTests
{
    private const string Before = "20261220084532_Scrum1250VdrReviewStep", LastDrop = "20261223180000_Scrum1350ConditionReadingStagedImport";

    [Fact]
    public void The_batch_table_of_the_migration_has_the_columns_the_start_moves_into_the_model()
    {
        // the update makes the table under the old names, and the start after it moves it into the model
        var payload = ShippedDefinitions.Payload("model", "core.staged-import-batch");
        var legacy = ModelLegacy.Parse(payload["legacy"])!;
        var old = legacy.Columns.ToDictionary(c => c.Value, c => c.Key, StringComparer.Ordinal);
        var model = ModelRecords.Parse("core", "staged-import-batch", payload);
        string[] moved = ["[Id] int", "[RecordKey] nvarchar(100)", "[IsActive] bit", "[CreatedAtUtc] datetime2", "[CreatedBy] nvarchar(256)", "[UpdatedAtUtc] datetime2",
            "[UpdatedBy] nvarchar(256)", "[RowVersion] rowversion", .. model.Fields.Select(f => $"[{old.GetValueOrDefault(f.Name, f.Name)}] {RecordSql.SqlTypeOf(f.Type, f.MaxLength, f.Multiline, f.Precision, f.Scale)}")];
        foreach (Match column in Regex.Matches(Scrum1386OldUploads.BatchTable, @"\[(\w+)\] (int|bit|datetime2|rowversion|nvarchar\(\w+\))")) Assert.Contains(column.Value, moved);
    }

    /// <summary>Heavy: the old state, the update, and a second run.</summary>
    [Fact]
    public async Task Finished_uploads_stay_and_a_waiting_one_is_kept_without_the_batch_table()
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        await using var db = sql.NewContext();
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(Before);
        await db.Database.ExecuteSqlRawAsync("DROP TABLE IF EXISTS [mod].[staged_import_batch];");
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO [dbo].[FunctionalLocationImportBatches] ([FileName], [ImportDate], [Status])
            VALUES (N'done.xlsx', '2026-05-01', N'Committed'), (N'waiting.xlsx', '2026-06-01', N'Staging');
            """);

        await migrator.MigrateAsync(LastDrop);

        Assert.Equal(1, await sql.ScalarIntAsync("SELECT COUNT(*) FROM [mod].[staged_import_batch] WHERE [fileName] = N'done.xlsx' AND [status] = N'Committed' AND [profileKey] = N'fl-import-stage'"));
        Assert.Equal(1, await sql.ScalarIntAsync("SELECT COUNT(*) FROM [mod].[staged_import_batch] WHERE [fileName] = N'waiting.xlsx' AND [status] = N'Discarded'"));
        await db.Database.ExecuteSqlRawAsync(Scrum1386OldUploads.Keep("FunctionalLocationImport", "fl-import-stage", "assets.functional-location"));   // the tables are gone: nothing to do
        Assert.Equal(2, await sql.ScalarIntAsync("SELECT COUNT(*) FROM [mod].[staged_import_batch]"));
    }
}
