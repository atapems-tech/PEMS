using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1302 (E1-A9 part b of SCRUM-1250, A7): a model adopts the dbo table of a catalog entity. The definition is checked against the catalog (entity, properties, types, one writer per
/// table), the schema plans nothing for it, and RecordSql reads its dbo table and columns once start resolved them from the EF metadata. Synthetic data only; the catalog is a fake.
/// </summary>
public sealed class ModelAdoptionTests
{
    private const string Minute = """
        { "adopt": { "entity": "Meeting", "columns": { "title": "Title", "meeting-date": "MeetingDate" }, "system": { "is-active": "IsActive", "created-at": "CreatedDate" }, "write": false },
          "titleField": "title",
          "fields": [
            { "slug": "title", "type": "text", "maxLength": 200, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "meeting-date", "type": "datetime", "title": { "fa": "تاریخ جلسه", "en": "Meeting date" } } ] }
        """;

    private static EntityCatalog Catalog(bool catalogWrites = false)
        => new EntityCatalog().Add<Meeting>("MeetingId", b => { b.Read("Desk.Meeting.Read").Readable("Title", "MeetingDate", "IsActive", "CreatedDate"); if (catalogWrites) b.Edit("Desk.Meeting.Edit").Writable("Title"); });

    private static IReadOnlyList<DefinitionFieldError> Check(string payload, bool catalogWrites = false)
        => new ModelDefinitionKind(Catalog(catalogWrites)).Validate(payload, new DefinitionLimits());

    [Fact]
    public void A_catalog_entity_may_be_adopted()
    {
        Assert.Empty(Check(Minute));
        var adopt = ModelRecords.Parse("desk", "minute", Minute).Adopt!;
        Assert.Equal(("Meeting", "MeetingDate", false), (adopt.Entity, adopt.Columns["meeting-date"], adopt.Write));
    }

    public static TheoryData<string, bool, string, string> BadAdoptions => new()
    {
        { Minute.Replace("\"entity\": \"Meeting\"", "\"entity\": \"Gathering\"", StringComparison.Ordinal), false, "/adopt/entity", "unknown-entity" },
        { Minute.Replace("\"title\": \"Title\"", "\"title\": \"Headline\"", StringComparison.Ordinal), false, "/adopt/columns/title", "unknown-property" },
        { Minute.Replace("\"titleField\": \"title\",", "\"titleField\": \"title\", \"legacy\": { \"recordType\": \"desk-minute\" },", StringComparison.Ordinal), false, "/legacy", "not-applicable" },
        { Minute.Replace("\"titleField\": \"title\",", "\"titleField\": \"title\", \"indexes\": [ { \"fields\": [\"title\"] } ],", StringComparison.Ordinal), false, "/indexes", "not-applicable" },
        { Minute.Replace("\"write\": false", "\"write\": true", StringComparison.Ordinal), true, "/adopt/write", "not-allowed" },
        { Minute.Replace("\"type\": \"datetime\"", "\"type\": \"number\"", StringComparison.Ordinal), false, "/adopt/columns/meeting-date", "wrong-type" },
        { Minute.Replace(", \"created-at\": \"CreatedDate\"", "", StringComparison.Ordinal), false, "/adopt/system/created-at", "required" },
    };

    [Theory]
    [MemberData(nameof(BadAdoptions))]
    public void A_bad_adoption_is_refused(string payload, bool catalogWrites, string pointer, string code)
        => Assert.Contains(Check(payload, catalogWrites), e => e.Pointer == pointer && e.Code == code);

    [Fact]
    public void The_schema_plan_of_an_adopted_model_is_empty()
    {
        var (changes, problems) = ModelSchemaPlanner.Plan(ModelTable.Parse("desk", "minute", System.Text.Json.Nodes.JsonNode.Parse(Minute)!.AsObject()), null);
        Assert.Empty(changes);
        Assert.Empty(problems);
    }

    [Fact]
    public void The_sql_of_an_adopted_model_names_the_dbo_table_and_columns()
    {
        var type = ModelRecords.Parse("adoptqa", "minute", Minute);
        Assert.Throws<ArgumentException>(() => RecordSql.Column(type, "title"));   // unresolved: fail closed
        ModelAdoptions.Set(type.Key, new AdoptedTable("[dbo].[Meetings]", new Dictionary<string, string>
        {
            ["id"] = "[MeetingId]", ["title"] = "[Title]", ["meeting-date"] = "[MeetingDate]", ["is-active"] = "[IsActive]", ["created-at"] = "[CreatedDate]",
        }));
        Assert.Equal("[dbo].[Meetings]", RecordSql.Quoted(type.Key));
        Assert.Equal(("[Title]", "[MeetingId]", "[IsActive]"), (RecordSql.Column(type, "title"), RecordSql.Sys(type, "id"), RecordSql.Sys(type, "isActive")));
        Assert.Throws<ArgumentException>(() => RecordSql.Sys(type, "createdBy"));   // not mapped
    }

    [Fact]
    public void rowAccess_needing_created_by_is_refused_when_system_does_not_map_it()
    {
        var payload = Minute.Replace("\"titleField\": \"title\",", "\"titleField\": \"title\", \"rowAccess\": [ { \"roles\": [\"Desk.Reader\"], \"where\": { \"created-by\": \"$user\" } } ],", StringComparison.Ordinal);
        Assert.Contains(Check(payload), e => e.Pointer == "/rowAccess/0/where/created-by" && e.Code == "unknown-field");
    }

    [Fact]
    public void A_read_only_adoption_refuses_every_write()
    {
        Assert.False(RecordWrites.ReadOnly(ModelRecords.Parse("desk", "minute", Minute))!.Ok);
        Assert.Null(RecordWrites.ReadOnly(ModelRecords.Parse("desk", "minute", Minute.Replace("\"adopt\"", "\"adopted-no\"", StringComparison.Ordinal))));
    }
}
