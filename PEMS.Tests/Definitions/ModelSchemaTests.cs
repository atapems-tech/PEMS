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
        static (ModelTable Table, RecordType Type) Read(string key, bool written)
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
    public void A_converted_model_moves_its_record_table_once_with_every_row()   // SCRUM-1270
    {
        const string converted = """
            { "fields": [
                { "slug": "survey", "type": "lookup", "target": "survey.survey", "title": { "fa": "پرسشنامه", "en": "Survey" } },
                { "slug": "item-order", "type": "number", "title": { "fa": "ترتیب", "en": "Order" } },
                { "slug": "kind", "type": "choice", "title": { "fa": "نوع", "en": "Kind" }, "choices": [ { "slug": "rating", "title": { "fa": "امتیاز", "en": "Rating" } } ] } ],
              "rowAccess": [ { "roles": ["Admin"] }, { "roles": ["Reader"], "where": { "item-order": 1 } } ],
              "legacy": { "recordType": "test-question", "columns": { "surveyId": "survey", "itemOrder": "item-order" },
                          "choices": [ { "column": "kindId", "field": "kind", "recordType": "test-question-kind", "value": "code" } ] } }
            """;
        Assert.Empty(Check(converted));
        var table = ModelTable.Parse("survey", "question", (JsonObject)JsonNode.Parse(converted)!, 1);
        var move = ModelSchemaPlanner.Move(table, ["Id", "RecordKey", "IsActive", "CreatedAtUtc", "CreatedBy", "UpdatedAtUtc", "UpdatedBy", "RowVersion", "surveyId", "itemOrder", "kindId"]);
        Assert.Equal("ALTER SCHEMA [survey] TRANSFER [mod].[test_question];", move[0].Sql);
        Assert.Equal("EXEC sp_rename N'[survey].[test_question]', N'question';", move[1].Sql);
        Assert.Equal("DROP INDEX IF EXISTS [UX_test_question_RecordKey] ON [survey].[question];", move[2].Sql);   // SCRUM-1420: its filter names the column, so the rename would be refused
        Assert.Contains(move, c => c.Sql == "EXEC sp_rename N'[survey].[question].[Id]', N'id', N'COLUMN';");
        Assert.Contains(move, c => c.Sql == "EXEC sp_rename N'[survey].[question].[CreatedAtUtc]', N'created-at', N'COLUMN';");
        Assert.Contains(move, c => c.Sql == "EXEC sp_rename N'[survey].[question].[RecordKey]', N'record-key', N'COLUMN';");
        Assert.Contains(move, c => c.Sql == "EXEC sp_rename N'[survey].[question].[itemOrder]', N'item-order', N'COLUMN';");
        Assert.DoesNotContain(move, c => c.Sql.Contains("kindId", StringComparison.Ordinal));   // a column the model does not map stays as it is
        Assert.Equal(13, move.Count);   // move, rename, the index of the record keys, eight system columns (Id to id is a change of case), two fields
        var fill = Assert.Single(ModelSchemaPlanner.FillChoices(table));
        Assert.Equal("UPDATE t SET t.[kind] = LOWER(REPLACE(REPLACE(LTRIM(RTRIM(v.[code])), N'_', N'-'), N' ', N'-')) FROM [survey].[question] t INNER JOIN [mod].[test_question_kind] v ON v.[Id] = t.[kindId] WHERE t.[kind] IS NULL;", fill.Sql);
        Assert.Empty(ModelSchemaPlanner.Move(Table(), ["Id"]));   // no legacy, no move
        Assert.Contains(Check("""{ "fields": [ { "slug": "a", "type": "date", "title": { "fa": "الف", "en": "A" } } ], "legacy": { "recordType": "x", "columns": { "aDate": "b" } } }"""), e => e.Pointer == "/legacy/columns/aDate");
        Assert.Contains(Check("""{ "fields": [ { "slug": "a", "type": "date", "title": { "fa": "الف", "en": "A" } } ], "legacy": { "recordType": "x", "choices": [ { "column": "k", "field": "a", "recordType": "y", "value": "code" } ] } }"""), e => e.Pointer == "/legacy/choices/0/field");
        Assert.Contains(Check("""{ "fields": [ { "slug": "a", "type": "date", "title": { "fa": "الف", "en": "A" } } ], "rowAccess": [ { "roles": ["R"], "where": { "b": 1 } } ] }"""), e => e.Pointer == "/rowAccess/0/where/b");
    }

    [Fact]
    public void A_move_that_stopped_halfway_is_finished_not_planned_over()   // SCRUM-1270 (recovery)
    {
        const string converted = """
            { "fields": [
                { "slug": "item-order", "type": "number", "title": { "fa": "ترتیب", "en": "Order" } },
                { "slug": "kind", "type": "choice", "title": { "fa": "نوع", "en": "Kind" }, "choices": [ { "slug": "rating", "title": { "fa": "امتیاز", "en": "Rating" } } ] } ],
              "legacy": { "recordType": "test-question", "columns": { "itemOrder": "item-order" },
                          "choices": [ { "column": "kindId", "field": "kind", "recordType": "test-question-kind", "value": "code" } ] } }
            """;
        var table = ModelTable.Parse("survey", "question", (JsonObject)JsonNode.Parse(converted)!, 1);
        // the table was transferred but not renamed: only the renames are planned, from its name in the module's schema
        var renameOnly = ModelSchemaPlanner.Move(table, ["Id", "itemOrder"], transferred: true);
        Assert.DoesNotContain(renameOnly, c => c.Change == "move-table");
        Assert.Equal("EXEC sp_rename N'[survey].[test_question]', N'question';", renameOnly[0].Sql);
        // an empty model table was made over the half move: it is dropped first, only while it has no row
        var over = ModelSchemaPlanner.Move(table, ["Id", "itemOrder"], transferred: true, replaceEmpty: true);
        Assert.Equal("drop-empty-table", over[0].Change);
        Assert.StartsWith("IF EXISTS (SELECT 1 FROM [survey].[question]) THROW 50000,", over[0].Sql, StringComparison.Ordinal);
        Assert.EndsWith("DROP TABLE [survey].[question];", over[0].Sql, StringComparison.Ordinal);
        // a rename that did not run is planned again; a change of case only is not; nothing is planned for a column already renamed
        var halfRenamed = new ExistingTable(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Id"] = "int", ["record-key"] = "nvarchar(100)", ["IsActive"] = "bit", ["itemOrder"] = "int", ["kindId"] = "int",
        }, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        var resume = ModelSchemaPlanner.Resume(table, halfRenamed);
        Assert.Contains(resume, c => c.Sql == "EXEC sp_rename N'[survey].[question].[itemOrder]', N'item-order', N'COLUMN';");
        Assert.Contains(resume, c => c.Sql == "EXEC sp_rename N'[survey].[question].[IsActive]', N'is-active', N'COLUMN';");
        Assert.DoesNotContain(resume, c => c.Sql.Contains("[Id]", StringComparison.Ordinal) || c.Sql.Contains("RecordKey", StringComparison.Ordinal));
        Assert.Equal(2, resume.Count);
        // the planner would otherwise add item-order empty next to itemOrder: the applier runs the renames first
        Assert.Contains(ModelSchemaPlanner.Plan(table, halfRenamed).Changes, c => c.Change == "add-column" && c.Target.EndsWith("[item-order]", StringComparison.Ordinal));
        // a choice fill is planned while the old column is there (the applier asks whether a row still waits); not on a table without it
        Assert.Single(ModelSchemaPlanner.FillChoices(table, halfRenamed));
        Assert.Empty(ModelSchemaPlanner.FillChoices(table, new ExistingTable(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["id"] = "int" }, new HashSet<string>())));
        Assert.Equal("SELECT CASE WHEN EXISTS (SELECT 1 FROM [survey].[question] t INNER JOIN [mod].[test_question_kind] v ON v.[Id] = t.[kindId] WHERE t.[kind] IS NULL) THEN 1 ELSE 0 END;",
            ModelSchemaPlanner.ChoicePending(table, table.Legacy!.Choices[0]));
    }

    [Fact]
    public void The_saved_views_of_an_old_list_take_the_models_column_keys()   // SCRUM-1270
    {
        const string converted = """
            { "fields": [
                { "slug": "title", "type": "text", "title": { "fa": "عنوان", "en": "Title" } },
                { "slug": "open-date", "type": "date", "title": { "fa": "گشایش", "en": "Opens" } },
                { "slug": "questionnaire", "type": "lookup", "target": "survey.questionnaire", "title": { "fa": "پرسشنامه", "en": "Questionnaire" } } ],
              "legacy": { "recordType": "test-campaign", "columns": { "openDate": "open-date", "questionnaireId": "questionnaire" },
                          "views": [ { "key": "test-campaign", "columns": { "questionnaireName": "questionnaire" } } ] } }
            """;
        Assert.Empty(Check(converted));
        var table = ModelTable.Parse("survey", "campaign", (JsonObject)JsonNode.Parse(converted)!, 1);
        var view = Assert.Single(table.Legacy!.Views);
        var map = ModelLegacyViews.KeyMap(table, table.Legacy, view);
        var state = (JsonObject)JsonNode.Parse(ModelLegacyViews.Rename("""
            { "cols": [ { "key": "title", "visible": true }, { "key": "openDate", "width": 120 }, { "key": "questionnaireName", "visible": false }, { "key": "createdAtUtc" } ],
              "sort": [ { "key": "openDate", "desc": true }, { "key": "questionnaireName" } ], "filters": { "openDate": "2026", "questionnaireName": "x", "title": "a" }, "density": "compact" }
            """, map))!;
        Assert.Equal(new[] { "title", "open-date", "questionnaire_label", "created-at" }, ((JsonArray)state["cols"]!).Select(c => (string)c!["key"]!).ToArray());
        Assert.Equal("open-date", (string)Assert.Single((JsonArray)state["sort"]!)!["key"]!);   // a label column neither sorts nor filters
        Assert.Equal(new[] { "open-date", "title" }, ((JsonObject)state["filters"]!).Select(f => f.Key).OrderBy(k => k, StringComparer.Ordinal).ToArray());
        Assert.Equal("compact", (string)state["density"]!);
        Assert.Equal("not json", ModelLegacyViews.Rename("not json", map));
        Assert.Contains(Check(converted.Replace("\"questionnaireName\": \"questionnaire\"", "\"questionnaireName\": \"nothing\"", StringComparison.Ordinal)), e => e.Pointer == "/legacy/views/0/columns/questionnaireName");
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
        Assert.Equal("[mod].[tool_loans_loan]", ModelLegacy.Table("tool-loans-loan"));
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
