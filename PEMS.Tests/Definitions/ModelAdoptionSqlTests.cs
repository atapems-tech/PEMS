using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1302 (A7 of SCRUM-1250), heavy: an adopted model resolves its dbo table and columns from the EF metadata of its catalog entity, and the record engine's SQL reads the row EF
/// wrote. A synthetic meeting is written and removed. Run after R17 (the runner leaves SQL classes out of the light tiers).
/// </summary>
public sealed class ModelAdoptionSqlTests
{
    private const string Minute = """
        { "adopt": { "entity": "Meeting", "columns": { "title": "Title" }, "system": { "is-active": "IsActive", "created-at": "CreatedDate" } },
          "fields": [ { "slug": "title", "type": "text", "maxLength": 200, "title": { "fa": "عنوان", "en": "Title" } } ] }
        """;

    [Fact]
    public async Task The_record_sql_reads_the_dbo_rows()
    {
        await using var db = PemsDbContextFactory.CreateSqlServerOrThrow();
        var catalog = new EntityCatalog().Add<Meeting>("MeetingId", b => b.Read("Desk.Meeting.Read").Readable("Title", "IsActive", "CreatedDate"));
        var type = ModelRecords.Parse("adoptsql", "minute", Minute);
        Assert.Empty(ModelAdoptions.Register(type, catalog, db.Model));
        var meeting = new Meeting { Title = "QA adopted " + Guid.NewGuid().ToString("N")[..8] };
        db.Meetings.Add(meeting);
        await db.SaveChangesAsync();
        try
        {
            await db.Database.OpenConnectionAsync();
            await using var command = db.Database.GetDbConnection().CreateCommand();
            command.CommandText = $"SELECT {RecordSql.Column(type, "title")} FROM {RecordSql.Quoted(type.Key)} WHERE {RecordSql.Sys(type, "id")} = {meeting.MeetingId.ToString(CultureInfo.InvariantCulture)};";
            Assert.Equal(meeting.Title, (string?)await command.ExecuteScalarAsync());
        }
        finally
        {
            db.Meetings.Remove(meeting);
            await db.SaveChangesAsync();
        }
    }

    // SCRUM-1302 (A8): a reference on the task's two columns (RelatedId, RelatedType) reads as target/id
    private const string Note = """
        { "adopt": { "entity": "TaskItem",
                     "columns": { "title": "Title", "related": { "id": "RelatedId", "type": "RelatedType", "types": { "desk.meeting": "Meeting", "desk.minute": "Minute" } } },
                     "system": { "is-active": "IsActive", "created-at": "CreatedDate" } },
          "fields": [
            { "slug": "title", "type": "text", "maxLength": 200, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "related", "type": "reference", "targets": [ "desk.meeting", "desk.minute" ], "title": { "fa": "مرتبط", "en": "Related" } } ] }
        """;

    [Fact]
    public async Task A_reference_on_two_columns_reads_as_target_and_id()
    {
        await using var db = PemsDbContextFactory.CreateSqlServerOrThrow();
        var catalog = new EntityCatalog().Add<TaskItem>("TaskItemId", b => b.Read("Task.Read").Readable("Title", "RelatedId", "RelatedType", "IsActive", "CreatedDate"));
        var type = ModelRecords.Parse("adoptsql", "note", Note);
        Assert.Empty(ModelAdoptions.Register(type, catalog, db.Model));
        var mark = "QA adopted " + Guid.NewGuid().ToString("N")[..8];
        var minute = new TaskItem { Title = mark, RelatedType = "Minute", RelatedId = 5 };
        var other = new TaskItem { Title = mark, RelatedType = "Other", RelatedId = 6 };
        db.TaskItems.AddRange(minute, other);
        await db.SaveChangesAsync();
        try
        {
            await db.Database.OpenConnectionAsync();
            async Task<object?> Related(int id)
            {
                await using var command = db.Database.GetDbConnection().CreateCommand();
                command.CommandText = $"SELECT {RecordSql.Column(type, "related")} FROM {RecordSql.Quoted(type.Key)} WHERE {RecordSql.Sys(type, "id")} = {id.ToString(CultureInfo.InvariantCulture)};";
                return await command.ExecuteScalarAsync();
            }
            Assert.Equal("desk.minute/5", await Related(minute.TaskItemId));
            Assert.Equal(DBNull.Value, await Related(other.TaskItemId));   // a type value no target names reads empty
        }
        finally
        {
            db.TaskItems.RemoveRange(minute, other);
            await db.SaveChangesAsync();
        }
    }
}
