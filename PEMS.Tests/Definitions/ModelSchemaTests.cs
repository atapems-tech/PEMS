using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1252 (design §3.4, §3.4d): the model and screen kinds (their samples), and the general schema applier's SQL: [module].[model], bracketed slugs, system columns as slugs, additive only.</summary>
public sealed class ModelSchemaTests
{
    private const string Sample = """
        { "titleField": "title",
          "fields": [
            { "slug": "title", "type": "text", "maxLength": 200, "required": true, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "due-date", "type": "date", "title": { "fa": "سررسید", "en": "Due date" } },
            { "slug": "cost", "type": "decimal", "precision": 12, "scale": 2, "title": { "fa": "هزینه", "en": "Cost" } },
            { "slug": "notes", "type": "text", "multiline": true, "title": { "fa": "یادداشت", "en": "Notes" } },
            { "slug": "kind", "type": "choice", "title": { "fa": "نوع", "en": "Kind" }, "choices": [ { "slug": "single", "title": { "fa": "تک", "en": "Single" } } ] },
            { "slug": "survey", "type": "lookup", "target": "survey.survey", "title": { "fa": "پرسشنامه", "en": "Survey" } } ],
          "indexes": [ { "fields": ["title", "is-active"], "unique": true }, { "fields": ["due-date"] } ] }
        """;

    private static IReadOnlyList<DefinitionFieldError> Check(string payload) => new ModelDefinitionKind().Validate(payload, new DefinitionLimits());

    private static ModelTable Table(string payload = Sample) => ModelTable.Parse("work-orders", "work-order", (JsonObject)JsonNode.Parse(payload)!, 3);

    [Fact]
    public void The_model_sample_is_valid_and_points_to_its_lookups()
    {
        Assert.Empty(Check(Sample));
        Assert.Contains(new ModelDefinitionKind().References(Sample), r => r.ToKind == "model" && r.ToKey == "survey.survey" && r.Role == "lookup");
    }

    [Theory]
    [InlineData("""{ "fields": [ { "slug": "Due_Date", "type": "date", "title": { "fa": "الف", "en": "A" } } ] }""", "/fields/0/slug")]
    [InlineData("""{ "fields": [ { "slug": "created-at", "type": "date", "title": { "fa": "الف", "en": "A" } } ] }""", "/fields/0/slug")]
    [InlineData("""{ "fields": [ { "slug": "a", "type": "date", "title": { "fa": "الف", "en": "A" } }, { "slug": "a", "type": "date", "title": { "fa": "ب", "en": "B" } } ] }""", "/fields/1/slug")]
    [InlineData("""{ "fields": [ { "slug": "a", "type": "money", "title": { "fa": "الف", "en": "A" } } ] }""", "/fields/0/type")]
    [InlineData("""{ "fields": [ { "slug": "a", "type": "date", "title": { "en": "A" } } ] }""", "/fields/0/title")]
    [InlineData("""{ "fields": [ { "slug": "a", "type": "lookup", "title": { "fa": "الف", "en": "A" } } ] }""", "/fields/0/target")]
    [InlineData("""{ "fields": [ { "slug": "a", "type": "text", "multiline": true, "title": { "fa": "الف", "en": "A" } } ], "indexes": [ { "fields": ["a"] } ] }""", "/indexes/0/fields")]
    [InlineData("""{ "fields": [ { "slug": "a", "type": "date", "title": { "fa": "الف", "en": "A" } } ], "indexes": [ { "fields": ["b"] } ] }""", "/indexes/0/fields")]
    [InlineData("""{ "fields": [ { "slug": "a", "type": "date", "title": { "fa": "الف", "en": "A" } } ], "rowAccess": [ { "roles": ["R"], "where": { "b": 1 } } ] }""", "/rowAccess/0/where/b")]
    [InlineData("""{ "fields": [], "table": "x" }""", "/table")]
    [InlineData("""{ }""", "/fields")]
    public void A_wrong_model_is_refused_at_the_pointer(string payload, string pointer) => Assert.Contains(Check(payload), e => e.Pointer == pointer);

    [Fact]
    public void The_screen_sample_is_valid()
    {
        Assert.Empty(new ScreenDefinitionKind().Validate("""{ "purpose": "dashboard" }""", new DefinitionLimits()));
        Assert.NotEmpty(new ScreenDefinitionKind().Validate("""{ "purpose": "poster" }""", new DefinitionLimits()));
    }

    [Fact]
    public void The_size_a_decimal_leaves_out_is_that_of_its_column()   // SCRUM-1446: a shipped model leaves 18 and 2 out, a stored one may write them: the same table, the same record
    {
        static (ModelTable Table, RecordModel Type) Read(string key, bool written)
        {
            var payload = (JsonObject)JsonNode.Parse(ShippedDefinitions.ContainerText("model", key))!["payload"]!;
            foreach (var field in (payload["fields"] as JsonArray ?? []).OfType<JsonObject>().Where(f => (string?)f["type"] == "decimal"))
                foreach (var (name, value) in new[] { ("precision", 18), ("scale", 2) })
                    if (written) field[name] ??= value; else if (field[name]?.GetValue<int>() == value) field.Remove(name);
            var root = (JsonObject)JsonNode.Parse(DefinitionSections.Head("model", key, payload)!.PayloadJson)!;
            var at = key.IndexOf('.', StringComparison.Ordinal);
            return (ModelTable.Parse(key[..at], key[(at + 1)..], root), ModelRecords.Parse(key[..at], key[(at + 1)..], root));
        }
        var decimals = 0;
        foreach (var key in Directory.EnumerateFiles(Path.Combine(ShippedDefinitions.Folder, "model", "core"), "*.json").Select(f => Path.GetFileNameWithoutExtension(f)!))
        {
            var (short_, long_) = (Read(key, false), Read(key, true));
            Assert.Equal(long_.Type.Fields.Select(f => (f.Name, f.SqlType)), short_.Type.Fields.Select(f => (f.Name, f.SqlType)));
            var made = new ExistingTable(long_.Table.Fields.ToDictionary(f => long_.Table.ColumnOf(f.Slug), f => f.SqlType, StringComparer.OrdinalIgnoreCase), new HashSet<string>());
            Assert.Equal(long_.Table.Fields.Select(f => (f.Slug, f.SqlType)), short_.Table.Fields.Select(f => (f.Slug, f.SqlType)));
            if (short_.Table.Changed.Count == 0) Assert.DoesNotContain(ModelSchemaPlanner.Plan(short_.Table, made).Changes, c => c.Change.EndsWith("-column", StringComparison.Ordinal) && !c.Target.EndsWith("[record-key]", StringComparison.Ordinal));
            decimals += short_.Type.Fields.Count(f => f.Type == "decimal");
        }
        Assert.True(decimals > 300, $"{decimals} decimals");
    }

    [Fact]
    public void A_new_table_is_module_dot_model_with_slug_system_columns_and_bracketed_fields()
    {
        var (changes, problems) = ModelSchemaPlanner.Plan(Table(), null);
        Assert.Empty(problems);
        Assert.Equal(["create-table", "add-index", "add-index", "add-index"], changes.Select(c => c.Change).ToList());
        var create = changes[0].Sql;
        Assert.StartsWith("CREATE TABLE [work-orders].[work-order] ([id] int IDENTITY(1,1) NOT NULL CONSTRAINT [pk-work-order] PRIMARY KEY, [is-active] bit NOT NULL", create, StringComparison.Ordinal);
        foreach (var system in new[] { "[created-at] datetime2", "[created-by] nvarchar(256)", "[updated-at] datetime2", "[updated-by] nvarchar(256)", "[row-version] rowversion" })
            Assert.Contains(system, create, StringComparison.Ordinal);
        Assert.Contains("[title] nvarchar(200) NULL", create, StringComparison.Ordinal);
        Assert.Contains("[due-date] date NULL", create, StringComparison.Ordinal);
        Assert.Contains("[cost] decimal(12,2) NULL", create, StringComparison.Ordinal);
        Assert.Contains("[notes] nvarchar(max) NULL", create, StringComparison.Ordinal);
        Assert.Contains("[survey] int NULL", create, StringComparison.Ordinal);
        Assert.Equal("CREATE UNIQUE INDEX [ux-title-is-active] ON [work-orders].[work-order] ([title], [is-active]);", changes[1].Sql);
        Assert.Equal("CREATE INDEX [ix-due-date] ON [work-orders].[work-order] ([due-date]);", changes[2].Sql);
        Assert.Contains("[record-key] nvarchar(100) NULL", create, StringComparison.Ordinal);   // SCRUM-1303 (G-RD): the stable key of a shipped row, unique where set
        Assert.Equal("CREATE UNIQUE INDEX [ux-record-key] ON [work-orders].[work-order] ([record-key]) WHERE [record-key] IS NOT NULL;", changes[3].Sql);
        Assert.Equal("IF SCHEMA_ID(N'work-orders') IS NULL EXEC(N'CREATE SCHEMA [work-orders]');", ModelSql.EnsureSchema("work-orders"));
    }

    [Fact]
    public void An_existing_table_gets_only_additive_changes()
    {
        var existing = new ExistingTable(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["id"] = "int", ["title"] = "nvarchar(100)", ["due-date"] = "date", ["cost"] = "decimal(14,2)", ["kind"] = "nvarchar(100)", ["survey"] = "nvarchar(50)",
        }, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ux-title-is-active" });
        var (changes, problems) = ModelSchemaPlanner.Plan(Table(), existing);
        Assert.Contains(changes, c => c.Change == "widen-column" && c.Sql == "ALTER TABLE [work-orders].[work-order] ALTER COLUMN [title] nvarchar(200) NULL;");
        Assert.Contains(changes, c => c.Change == "add-column" && c.Sql == "ALTER TABLE [work-orders].[work-order] ADD [notes] nvarchar(max) NULL;");
        Assert.Contains(changes, c => c.Change == "add-index" && c.Sql.Contains("[ix-due-date]", StringComparison.Ordinal));
        Assert.Contains(changes, c => c.Change == "add-column" && c.Sql == "ALTER TABLE [work-orders].[work-order] ADD [record-key] nvarchar(100) NULL;");   // SCRUM-1303: a table made before it
        Assert.Contains(changes, c => c.Change == "add-index" && c.Sql.Contains("[ux-record-key]", StringComparison.Ordinal));
        Assert.DoesNotContain(changes, c => c.Sql.Contains("ux-title-is-active", StringComparison.Ordinal));   // the index is there already
        Assert.DoesNotContain(changes, c => c.Target.EndsWith("[cost]", StringComparison.Ordinal));          // decimal(14,2) to (12,2) would narrow
        Assert.DoesNotContain(changes, c => c.Target.EndsWith("[survey]", StringComparison.Ordinal));        // a type change
        Assert.DoesNotContain(changes, c => c.Sql.Contains("DROP", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(2, problems.Count);
    }

    [Theory]
    [InlineData("nvarchar(100)", "nvarchar(200)", true)]
    [InlineData("nvarchar(100)", "nvarchar(max)", true)]
    [InlineData("nvarchar(max)", "nvarchar(4000)", false)]
    [InlineData("nvarchar(200)", "nvarchar(100)", false)]
    [InlineData("decimal(12,2)", "decimal(14,2)", true)]
    [InlineData("decimal(12,2)", "decimal(13,3)", true)]
    [InlineData("decimal(12,2)", "decimal(12,3)", false)]
    [InlineData("decimal(12,2)", "decimal(12,2)", false)]
    [InlineData("int", "nvarchar(100)", false)]
    [InlineData("date", "datetime2", false)]
    public void Only_a_longer_text_or_more_digits_widen(string declared, string wanted, bool widens) => Assert.Equal(widens, ModelSchemaPlanner.Widens(declared, wanted));

    [Fact]
    public void A_table_with_record_key_and_its_index_gets_neither_again()   // SCRUM-1303 (G-RD); a moved record table keeps its UX_..._RecordKey
    {
        foreach (var index in new[] { "ux-record-key", "UX_test_question_RecordKey" })
        {
            var existing = new ExistingTable(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["id"] = "int", ["record-key"] = "nvarchar(100)" },
                new HashSet<string>(StringComparer.OrdinalIgnoreCase) { index });
            Assert.DoesNotContain(ModelSchemaPlanner.Plan(Table(), existing).Changes, c => c.Target.Contains("record-key", StringComparison.Ordinal));
        }
        Assert.Single(ModelSchemaPlanner.Plan(Table("""{ "fields": [ { "slug": "record-key", "type": "text" } ] }"""), null).Problems);   // a reserved slug
    }

    [Fact]
    public void A_field_with_a_system_column_slug_leaves_the_table_alone()
    {
        var (changes, problems) = ModelSchemaPlanner.Plan(Table("""{ "fields": [ { "slug": "created-by", "type": "user" } ] }"""), null);
        Assert.Empty(changes);
        Assert.Single(problems);
    }

    [Fact]
    public void Names_are_slugs_only()
    {
        Assert.Equal("[work-orders].[work-order]", ModelSql.Table("work-orders", "work-order"));
        Assert.Throws<ArgumentException>(() => ModelSql.Name("x]; DROP TABLE y; --"));
        Assert.Throws<ArgumentException>(() => ModelSql.Table("dbo", "Work_Order"));
        var longIndex = ModelSql.IndexName(new ModelIndex(Enumerable.Range(0, 6).Select(i => new string('a', 50) + i).ToList(), false));
        Assert.True(longIndex.Length <= 128);
    }

    [Fact]
    public void The_record_types_keep_their_column_types()
    {
        Assert.Equal("nvarchar(200)", RecordSql.SqlTypeOf("text", null, false, 18, 2));
        Assert.Equal("nvarchar(max)", RecordSql.SqlTypeOf("text", null, true, 18, 2));
        Assert.Equal("int", RecordSql.SqlTypeOf("lookup", null, false, 18, 2));
        Assert.Equal("nvarchar(100)", RecordSql.SqlTypeOf("status", null, false, 18, 2));
    }

    [Fact]
    public void A_model_definition_key_is_module_dot_model()
    {
        var table = ModelTable.From(new PublishedDefinition("model", "work-orders.work-order", "core", 4, Sample, "h"));
        Assert.NotNull(table);
        Assert.Equal(("work-orders", "work-order", 4), (table.Module, table.Slug, table.Version));
        Assert.Null(ModelTable.From(new PublishedDefinition("model", "work-order", "core", 1, Sample, "h")));
    }
}
