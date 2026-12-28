using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1302 (E1-A9 part b of SCRUM-1250, A7): a model adopts the dbo table of a catalog entity. The definition is checked against the catalog (entity, properties, types, one writer per
/// table), the schema plans nothing for it, and RecordSql reads its dbo table and columns once start resolved them from the EF metadata. Synthetic data only; the catalog is a fake.
/// </summary>
public sealed class ModelAdoptionTests
{
    private const string Minute = """
        { "adopt": { "entity": "Project", "columns": { "title": "ProjectName", "meeting-date": "StartDate" }, "system": { "is-active": "IsActive", "created-at": "CreatedDate" }, "write": false },
          "titleField": "title",
          "fields": [
            { "slug": "title", "type": "text", "maxLength": 200, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "meeting-date", "type": "datetime", "title": { "fa": "تاریخ جلسه", "en": "Meeting date" } } ] }
        """;

    private static EntityCatalog Catalog(bool catalogWrites = false)
        => new EntityCatalog().Add<Project>("ProjectId", b => { b.Read("Desk.Meeting.Read").Readable("ProjectName", "StartDate", "IsActive", "CreatedDate"); if (catalogWrites) b.Edit("Desk.Meeting.Edit").Writable("ProjectName"); });

    private static IReadOnlyList<DefinitionFieldError> Check(string payload, bool catalogWrites = false)
        => new ModelDefinitionKind(Catalog(catalogWrites)).Validate(payload, new DefinitionLimits());

    [Fact]
    public void A_catalog_entity_may_be_adopted()
    {
        Assert.Empty(Check(Minute));
        var adopt = ModelRecords.Parse("desk", "minute", Minute).Adopt!;
        Assert.Equal(("Project", "StartDate", false), (adopt.Entity, adopt.Columns["meeting-date"], adopt.Write));
    }

    public static TheoryData<string, bool, string, string> BadAdoptions => new()
    {
        { Minute.Replace("\"entity\": \"Project\"", "\"entity\": \"Gathering\"", StringComparison.Ordinal), false, "/adopt/entity", "unknown-entity" },
        { Minute.Replace("\"title\": \"ProjectName\"", "\"title\": \"Headline\"", StringComparison.Ordinal), false, "/adopt/columns/title", "unknown-property" },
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
        ModelAdoptions.Set(type.Key, new AdoptedTable("[dbo].[Projects]", new Dictionary<string, string>
        {
            ["id"] = "[ProjectId]", ["title"] = "[ProjectName]", ["meeting-date"] = "[StartDate]", ["is-active"] = "[IsActive]", ["created-at"] = "[CreatedDate]",
        }));
        Assert.Equal("[dbo].[Projects]", RecordSql.Quoted(type.Key));
        Assert.Equal(("[ProjectName]", "[ProjectId]", "[IsActive]"), (RecordSql.Column(type, "title"), RecordSql.Column(type, "id"), RecordSql.Column(type, "is-active")));
        Assert.Throws<ArgumentException>(() => RecordSql.Column(type, "created-by"));   // not mapped
    }

    [Fact]
    public void rowAccess_needing_created_by_is_refused_when_system_does_not_map_it()
    {
        var payload = Minute.Replace("\"titleField\": \"title\",", "\"titleField\": \"title\", \"rowAccess\": [ { \"roles\": [\"Desk.Reader\"], \"where\": { \"created-by\": \"$user\" } } ],", StringComparison.Ordinal);
        Assert.Contains(Check(payload), e => e.Pointer == "/rowAccess/0/where/created-by" && e.Code == "unknown-field");
    }

    // SCRUM-1302 (A8): a reference on the entity's two columns, the key and the type
    private const string Note = """
        { "adopt": { "entity": "Notification",
                     "columns": { "title": "Title", "related": { "id": "RelatedId", "type": "RelatedType", "types": { "desk.meeting": "Meeting", "desk.minute": "Minute" } } },
                     "system": { "is-active": null, "created-at": "CreatedDate" } },
          "titleField": "title",
          "fields": [
            { "slug": "title", "type": "text", "maxLength": 200, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "related", "type": "reference", "targets": [ "desk.meeting", "desk.minute" ], "title": { "fa": "مرتبط", "en": "Related" } } ] }
        """;

    private static IReadOnlyList<DefinitionFieldError> CheckNote(string payload)
        => new ModelDefinitionKind(new EntityCatalog().Add<Notification>("NotificationId", b => b.Read("Task.Read").Readable("Title", "RelatedId", "RelatedType", "CreatedDate")))
            .Validate(payload, new DefinitionLimits());

    [Fact]
    public void A_reference_maps_to_the_key_and_type_columns()
    {
        Assert.Empty(CheckNote(Note));
        var adopt = ModelRecords.Parse("desk", "note", Note).Adopt!;
        var related = adopt.References["related"];
        Assert.Equal(("RelatedId", "RelatedType", "Minute"), (related.Id, related.Type, related.Types["desk.minute"]));
        Assert.False(adopt.Columns.ContainsKey("related"));
        // with one target the type column may be left out
        var single = Note.Replace(", \"type\": \"RelatedType\", \"types\": { \"desk.meeting\": \"Meeting\", \"desk.minute\": \"Minute\" }", "", StringComparison.Ordinal)
            .Replace("[ \"desk.meeting\", \"desk.minute\" ]", "[ \"desk.meeting\" ]", StringComparison.Ordinal);
        Assert.Empty(CheckNote(single));
        Assert.Null(ModelRecords.Parse("desk", "note", single).Adopt!.References["related"].Type);
    }

    public static TheoryData<string, string, string> BadReferenceMaps => new()
    {
        { Note.Replace(", \"type\": \"RelatedType\"", "", StringComparison.Ordinal), "/adopt/columns/related/type", "required" },
        { Note.Replace(", \"desk.minute\": \"Minute\"", "", StringComparison.Ordinal), "/adopt/columns/related/types/desk.minute", "required" },
        { Note.Replace("\"desk.minute\": \"Minute\"", "\"desk.minute\": \"Meeting\"", StringComparison.Ordinal), "/adopt/columns/related/types/desk.minute", "required" },
        { Note.Replace("\"desk.minute\": \"Minute\"", "\"desk.minute\": \"Minute\", \"desk.other\": \"Other\"", StringComparison.Ordinal), "/adopt/columns/related/types/desk.other", "unknown-target" },
        { Note.Replace("\"id\": \"RelatedId\"", "\"id\": \"Title\"", StringComparison.Ordinal), "/adopt/columns/related/id", "unknown-property" },
        { Note.Replace("\"type\": \"RelatedType\"", "\"type\": \"RelatedId\"", StringComparison.Ordinal), "/adopt/columns/related/type", "unknown-property" },
        { Note.Replace("\"types\":", "\"kinds\":", StringComparison.Ordinal), "/adopt/columns/related/kinds", "unknown-property" },
    };

    [Theory]
    [MemberData(nameof(BadReferenceMaps))]
    public void A_bad_reference_map_is_refused(string payload, string pointer, string code)
        => Assert.Contains(CheckNote(payload), e => e.Pointer == pointer && e.Code == code);

    [Fact]
    public void A_reference_on_two_columns_reads_as_target_and_id_and_writes_both()
    {
        var type = ModelRecords.Parse("adoptqa", "note", Note);
        var columns = new AdoptedReference("[RelatedId]", "[RelatedType]", type.Adopt!.References["related"].Types);
        ModelAdoptions.Set(type.Key, new AdoptedTable("[dbo].[Notifications]", new Dictionary<string, string>
        {
            ["id"] = "[NotificationId]", ["title"] = "[Title]", ["related"] = ModelAdoptions.ReadSql(columns, type.Field("related")!.Targets!), ["is-active"] = "[IsActive]", ["created-at"] = "[CreatedDate]",
        }) { References = new Dictionary<string, AdoptedReference> { ["related"] = columns } });
        Assert.Equal("(CASE [RelatedType] WHEN N'Meeting' THEN N'desk.meeting/' + CAST([RelatedId] AS nvarchar(20)) WHEN N'Minute' THEN N'desk.minute/' + CAST([RelatedId] AS nvarchar(20)) END)",
            RecordSql.Column(type, "related"));
        Assert.Equal(new (string, object?)[] { ("[RelatedId]", 7), ("[RelatedType]", "Minute") }, ModelAdoptions.WriteColumns(type, "related", "desk.minute/7").ToArray());
        Assert.Equal(new (string, object?)[] { ("[RelatedId]", null), ("[RelatedType]", null) }, ModelAdoptions.WriteColumns(type, "related", null).ToArray());
        Assert.Equal(new (string, object?)[] { ("[Title]", "Pump") }, ModelAdoptions.WriteColumns(type, "title", "Pump").ToArray());
        // one target, no type column: the key alone, the target fixed; a quote in a type value stays inside its literal
        Assert.Equal("(N'desk.meeting/' + CAST([OwnerId] AS nvarchar(20)))", ModelAdoptions.ReadSql(new AdoptedReference("[OwnerId]", null, new Dictionary<string, string>()), ["desk.meeting"]));
        Assert.Equal(new (string, object?)[] { ("[OwnerId]", 3) }, ModelAdoptions.Split(new AdoptedReference("[OwnerId]", null, new Dictionary<string, string>()), "desk.meeting/3").ToArray());
        Assert.Contains("WHEN N'O''Brien' THEN", ModelAdoptions.ReadSql(new AdoptedReference("[RelatedId]", "[RelatedType]", new Dictionary<string, string> { ["desk.meeting"] = "O'Brien" }), ["desk.meeting"]), StringComparison.Ordinal);
    }

    // SCRUM-1302 (A7): a writable adoption of an entity the catalog does not write, every system column mapped
    private const string Kpi = """
        { "adopt": { "entity": "KpiTarget", "columns": { "key": "KpiKey", "target": "TargetValue", "warn": "WarnValue" },
                     "system": { "is-active": "IsActive", "created-at": "CreatedDate", "created-by": "CreatedBy", "updated-at": "ModifiedDate", "updated-by": "ModifiedBy" }, "write": true },
          "titleField": "key",
          "fields": [
            { "slug": "key", "type": "text", "maxLength": 60, "required": true, "title": { "fa": "کلید", "en": "Key" } },
            { "slug": "target", "type": "decimal", "precision": 18, "scale": 4, "required": true, "title": { "fa": "هدف", "en": "Target" } },
            { "slug": "warn", "type": "decimal", "precision": 18, "scale": 4, "title": { "fa": "هشدار", "en": "Warning" } } ] }
        """;

    private static IReadOnlyList<DefinitionFieldError> CheckKpi(string payload)
        => new ModelDefinitionKind(new EntityCatalog().Add<KpiTarget>("KpiTargetId", b => b.Read("Kpi.Read").Readable("KpiKey", "TargetValue", "WarnValue", "IsActive", "CreatedDate")))
            .Validate(payload, new DefinitionLimits());

    [Fact]
    public void A_writable_adoption_maps_every_system_column()
    {
        Assert.Empty(CheckKpi(Kpi));
        var type = ModelRecords.Parse("desk", "kpi", Kpi);
        Assert.True(type.Adopt!.Write);
        Assert.Null(RecordWrites.ReadOnly(type));   // the engine writes it
        Assert.Contains(CheckKpi(Kpi.Replace(", \"updated-by\": \"ModifiedBy\"", "", StringComparison.Ordinal)), e => e.Pointer == "/adopt/system/updated-by" && e.Code == "required");
        Assert.Contains(CheckKpi(Kpi.Replace("\"updated-at\": \"ModifiedDate\"", "\"updated-at\": \"Modified\"", StringComparison.Ordinal)), e => e.Pointer == "/adopt/system/updated-at");
    }

    [Fact]
    public void A_read_only_adoption_refuses_every_write()
    {
        Assert.False(RecordWrites.ReadOnly(ModelRecords.Parse("desk", "minute", Minute))!.Ok);
        Assert.Null(RecordWrites.ReadOnly(ModelRecords.Parse("desk", "minute", Minute.Replace("\"adopt\"", "\"adopted-no\"", StringComparison.Ordinal))));
    }

    // SCRUM-1311: the entity's row version may be mapped as the system column row-version; an expected version then checks it, and without it the model offers no version
    [Fact]
    public void An_adoption_may_map_the_entity_row_version_and_only_a_byte_array_property()
    {
        var versioned = Kpi.Replace("\"updated-by\": \"ModifiedBy\" }", "\"updated-by\": \"ModifiedBy\", \"row-version\": \"RowVersion\" }", StringComparison.Ordinal);
        Assert.Contains("\"row-version\": \"RowVersion\"", versioned, StringComparison.Ordinal);
        Assert.Empty(CheckKpi(versioned));
        Assert.Contains(CheckKpi(versioned.Replace("\"row-version\": \"RowVersion\"", "\"row-version\": \"KpiKey\"", StringComparison.Ordinal)), e => e.Pointer == "/adopt/system/row-version" && e.Code == "unknown-property");
        Assert.Contains(CheckKpi(versioned.Replace("\"row-version\": \"RowVersion\"", "\"rowversion\": \"RowVersion\"", StringComparison.Ordinal)), e => e.Pointer == "/adopt/system/rowversion");
    }

    [Fact]
    public void The_version_column_of_an_adopted_model_is_the_mapped_one_or_none()
    {
        var plain = ModelRecords.Parse("adoptqa", "kpi-plain", Kpi);
        ModelAdoptions.Set(plain.Key, new AdoptedTable("[dbo].[KpiTargets]", new Dictionary<string, string> { ["id"] = "[KpiTargetId]", ["key"] = "[KpiKey]" }));
        var versioned = ModelRecords.Parse("adoptqa", "kpi-versioned", Kpi);
        ModelAdoptions.Set(versioned.Key, new AdoptedTable("[dbo].[KpiTargets]", new Dictionary<string, string> { ["id"] = "[KpiTargetId]", ["key"] = "[KpiKey]", [ModelAdoptions.VersionSlug] = "[RowVersion]" }));
        Assert.Null(ModelViews.VersionColumnOf(plain));                                             // no version offered: an update that names one is refused as stale, never a SQL error
        Assert.Equal("[RowVersion]", ModelViews.VersionColumnOf(versioned));
        Assert.Equal("[row-version]", ModelViews.VersionColumnOf(ModelRecords.Parse("adoptqa", "own", Minute.Replace("\"adopt\"", "\"adopted-no\"", StringComparison.Ordinal))));   // a model with its own table
    }
}
