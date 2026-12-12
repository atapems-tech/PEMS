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
}
