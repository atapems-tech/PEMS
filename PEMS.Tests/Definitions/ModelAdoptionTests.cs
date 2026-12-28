using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1302 (E1-A9 part b of SCRUM-1250, A7): a model adopts a table of the product, named in the definition. The definition is checked (table, columns, system
/// columns), the schema plans nothing for it, and RecordSql reads its dbo table and columns once start resolved them. Synthetic data only.
/// </summary>
public sealed class ModelAdoptionTests
{
    private const string Minute = """
        { "adopt": { "entity": "Project", "table": { "name": "Projects", "key": "ProjectId" }, "columns": { "title": "ProjectName", "meeting-date": "StartDate" }, "system": { "is-active": "IsActive", "created-at": "CreatedDate" }, "write": false },
          "titleField": "title",
          "fields": [
            { "slug": "title", "type": "text", "maxLength": 200, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "meeting-date", "type": "datetime", "title": { "fa": "تاریخ جلسه", "en": "Meeting date" } } ] }
        """;

    private static IReadOnlyList<DefinitionFieldError> Check(string payload)
        => new ModelDefinitionKind().Validate(payload, new DefinitionLimits());

    [Fact]
    public void A_table_may_be_adopted()
    {
        Assert.Empty(Check(Minute));
        var adopt = ModelRecords.Parse("desk", "minute", Minute).Adopt!;
        Assert.Equal(("Project", "StartDate", false), (adopt.Entity, adopt.Columns["meeting-date"], adopt.Write));
    }

    public static TheoryData<string, string, string> BadAdoptions => new()
    {
        { Minute.Replace("\"table\": { \"name\": \"Projects\", \"key\": \"ProjectId\" }, ", "", StringComparison.Ordinal), "/adopt/table", "wrong-type" },
        { Minute.Replace("\"title\": \"ProjectName\"", "\"title\": \"Head line\"", StringComparison.Ordinal), "/adopt/columns/title", "unknown-property" },
        { Minute.Replace("\"titleField\": \"title\",", "\"titleField\": \"title\", \"indexes\": [ { \"fields\": [\"title\"] } ],", StringComparison.Ordinal), "/indexes", "not-applicable" },
        { Minute.Replace(", \"created-at\": \"CreatedDate\"", "", StringComparison.Ordinal), "/adopt/system/created-at", "required" },
    };

    [Theory]
    [MemberData(nameof(BadAdoptions))]
    public void A_bad_adoption_is_refused(string payload, string pointer, string code)
        => Assert.Contains(Check(payload), e => e.Pointer == pointer && e.Code == code);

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

    // SCRUM-1302 (A7): a writable adoption, every system column mapped
    private const string Kpi = """
        { "adopt": { "entity": "KpiTarget", "table": { "name": "KpiTargets", "key": "KpiTargetId" }, "columns": { "key": "KpiKey", "target": "TargetValue", "warn": "WarnValue" },
                     "system": { "is-active": "IsActive", "created-at": "CreatedDate", "created-by": "CreatedBy", "updated-at": "ModifiedDate", "updated-by": "ModifiedBy" }, "write": true },
          "titleField": "key",
          "fields": [
            { "slug": "key", "type": "text", "maxLength": 60, "required": true, "title": { "fa": "کلید", "en": "Key" } },
            { "slug": "target", "type": "decimal", "precision": 18, "scale": 4, "required": true, "title": { "fa": "هدف", "en": "Target" } },
            { "slug": "warn", "type": "decimal", "precision": 18, "scale": 4, "title": { "fa": "هشدار", "en": "Warning" } } ] }
        """;

    private static IReadOnlyList<DefinitionFieldError> CheckKpi(string payload)
        => new ModelDefinitionKind()
            .Validate(payload, new DefinitionLimits());

    [Fact]
    public void A_writable_adoption_maps_every_system_column()
    {
        Assert.Empty(CheckKpi(Kpi));
        var type = ModelRecords.Parse("desk", "kpi", Kpi);
        Assert.True(type.Adopt!.Write);
        Assert.Null(RecordWrites.ReadOnly(type));   // the engine writes it
        Assert.Contains(CheckKpi(Kpi.Replace(", \"updated-by\": \"ModifiedBy\"", "", StringComparison.Ordinal)), e => e.Pointer == "/adopt/system/updated-by" && e.Code == "required");
        Assert.Contains(CheckKpi(Kpi.Replace("\"updated-at\": \"ModifiedDate\"", "\"updated-at\": \"Modified at\"", StringComparison.Ordinal)), e => e.Pointer == "/adopt/system/updated-at");
    }

    [Fact]
    public void A_read_only_adoption_refuses_every_write()
    {
        Assert.False(RecordWrites.ReadOnly(ModelRecords.Parse("desk", "minute", Minute))!.Ok);
        Assert.Null(RecordWrites.ReadOnly(ModelRecords.Parse("desk", "minute", Minute.Replace("\"adopt\"", "\"adopted-no\"", StringComparison.Ordinal))));
    }

    // SCRUM-1311: the table's row version may be mapped as the system column row-version; an expected version then checks it, and without it the model offers no version
    [Fact]
    public void An_adoption_may_map_the_row_version_of_its_table_by_its_slug()
    {
        var versioned = Kpi.Replace("\"updated-by\": \"ModifiedBy\" }", "\"updated-by\": \"ModifiedBy\", \"row-version\": \"RowVersion\" }", StringComparison.Ordinal);
        Assert.Contains("\"row-version\": \"RowVersion\"", versioned, StringComparison.Ordinal);
        Assert.Empty(CheckKpi(versioned));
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
