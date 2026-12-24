using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2, batch A; P1 to P4): what a model may adopt beyond one table with every system column: a table without is-active or created-at (P2), an entity over two tables read
/// through one view and written to the real tables (P1), a field stored in a side row (P3) and a list of linked ids kept in a join table (P4). The EF model is a small one of this file,
/// built without a database; every statement is the planned SQL of the pure parts. Synthetic data only.
/// </summary>
public sealed class ModelAdoptionWave2Tests
{
    public class W2Paper
    {
        public int W2PaperId { get; set; }
        public string PaperNo { get; set; } = "";
        public string? Title { get; set; }
        public bool IsActive { get; set; } = true;
        public DateTime CreatedDate { get; set; }
        public DateTime? ModifiedDate { get; set; }
        public int Kind { get; set; }
    }

    public class W2VendorPaper : W2Paper
    {
        public string? Status { get; set; }
        public int? VendorId { get; set; }
    }

    public class W2PaperText
    {
        public int W2PaperTextId { get; set; }
        public int W2PaperId { get; set; }
        public string LanguageCode { get; set; } = "";
        public string Title { get; set; } = "";
        public string Summary { get; set; } = "";
        public DateTime WrittenAt { get; set; }
    }

    public class W2PaperLink
    {
        public int W2PaperLinkId { get; set; }
        public int W2PaperId { get; set; }
        public int OtherPaperId { get; set; }
        public string Kind { get; set; } = "";
    }

    public class W2Note
    {
        public int W2NoteId { get; set; }
        public string Text { get; set; } = "";
        public DateTime CreatedDate { get; set; }
    }

    private sealed class W2Context(DbContextOptions<W2Context> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder b)
        {
            b.Entity<W2Paper>().ToTable("W2Papers").HasKey(x => x.W2PaperId);
            b.Entity<W2VendorPaper>().ToTable("W2VendorPapers");
            b.Entity<W2PaperText>().ToTable("W2PaperTexts").HasKey(x => x.W2PaperTextId);
            b.Entity<W2PaperLink>().ToTable("W2PaperLinks").HasKey(x => x.W2PaperLinkId);
            b.Entity<W2Note>().ToTable("W2Notes").HasKey(x => x.W2NoteId);
        }
    }

    private static readonly Lazy<Microsoft.EntityFrameworkCore.Metadata.IModel> Model = new(() =>
    {
        using var db = new W2Context(new DbContextOptionsBuilder<W2Context>().UseSqlServer("Server=none;Database=none").Options);
        return db.Model;
    });

    private static EntityCatalog Catalog() => new EntityCatalog()
        .Add<W2Paper>("W2PaperId", b => b.Read("W2.Read").Readable("PaperNo", "Title"))
        .Add<W2VendorPaper>("W2PaperId", b => b.Read("W2.Read").Readable("PaperNo", "Title", "Status"))
        .Add<W2Note>("W2NoteId", b => b.Read("W2.Read").Readable("Text"));

    private static IReadOnlyList<DefinitionFieldError> Check(string payload) => new ModelDefinitionKind(Catalog()).Validate(payload, new DefinitionLimits());

    private static string Field(string slug, string type = "text") => $$"""{ "slug": "{{slug}}", "type": "{{type}}", "title": { "fa": "فیلد", "en": "Field" } }""";

    // ---- P2 ----

    private static string Note(string system) => $$"""
        { "adopt": { "entity": "W2Note", "columns": { "text": "Text" }, "system": { {{system}} }, "write": true },
          "fields": [ {{Field("text")}} ] }
        """;

    private const string NoActive = "\"is-active\": null, \"created-at\": \"CreatedDate\", \"created-by\": null, \"updated-at\": null, \"updated-by\": null";

    [Fact]
    public void P2_is_active_and_created_at_may_be_null_but_not_left_out()
    {
        Assert.Empty(Check(Note(NoActive)));
        Assert.Empty(Check(Note(NoActive.Replace("\"created-at\": \"CreatedDate\"", "\"created-at\": null", StringComparison.Ordinal))));
        Assert.Contains(Check(Note(NoActive.Replace("\"is-active\": null, ", "", StringComparison.Ordinal))), e => e.Pointer == "/adopt/system/is-active" && e.Code == "required");
        Assert.Contains(Check(Note(NoActive.Replace("\"created-at\": \"CreatedDate\", ", "", StringComparison.Ordinal))), e => e.Pointer == "/adopt/system/created-at" && e.Code == "required");
    }

    [Fact]
    public async Task P2_a_table_without_is_active_reads_a_constant_inserts_without_it_and_is_never_switched_off()
    {
        var type = ModelRecords.Parse("w2note", "note", Note(NoActive.Replace("\"created-at\": \"CreatedDate\"", "\"created-at\": null", StringComparison.Ordinal)));
        Assert.Empty(ModelAdoptions.Register(type, Catalog(), Model.Value));
        // read: the two slugs are known names of the model and read constants, so a list, an options source and a sort have no unknown column
        Assert.Equal("(SELECT CAST(1 AS bit))", RecordSql.Sys(type, "isActive"));
        Assert.Equal("(SELECT CAST(NULL AS datetime2))", RecordSql.Column(type, "created-at"));
        Assert.False(ModelAdoptions.HasSystem(type, "isActive"));
        Assert.False(ModelAdoptions.HasSystem(type, "createdAtUtc"));
        Assert.True(ModelAdoptions.LacksActive(type));
        // the derived active switch is not offered
        Assert.Contains(ModelDerivedOff.Toggle, ModelDerivedOff.Of(JsonNode.Parse(Note(NoActive))!.AsObject()));
        // a toggle and a deactivating delete are refused at the start check; a hard delete and a toggle of another bool field are not
        var types = new Dictionary<string, RecordType> { [type.Key] = type };
        Assert.Contains("not-applicable", RecordSchemaApplier.NotApplicable("record.toggle", new JsonObject { ["recordType"] = type.Key }, types));
        Assert.Contains("not-applicable", RecordSchemaApplier.NotApplicable("record.delete", new JsonObject { ["recordType"] = type.Key, ["deactivate"] = true }, types));
        Assert.Null(RecordSchemaApplier.NotApplicable("record.delete", new JsonObject { ["recordType"] = type.Key }, types));
        Assert.Null(RecordSchemaApplier.NotApplicable("record.toggle", new JsonObject { ["recordType"] = type.Key, ["field"] = "done" }, types));
        // the refusal a user reads has both languages
        Assert.Contains("active column", ModelAdoptions.NoActive.Resolve(System.Globalization.CultureInfo.GetCultureInfo("en")), StringComparison.Ordinal);
        Assert.Contains("ستون فعال", ModelAdoptions.NoActive.Resolve(System.Globalization.CultureInfo.GetCultureInfo("fa")), StringComparison.Ordinal);
        await Task.CompletedTask;
    }

    [Fact]
    public void P2_a_model_that_maps_both_columns_is_unchanged()
    {
        var type = ModelRecords.Parse("w2note", "full", Note(NoActive));
        Assert.Empty(ModelAdoptions.Register(type, Catalog(), Model.Value));
        Assert.Equal("[CreatedDate]", RecordSql.Column(type, "created-at"));
        Assert.True(ModelAdoptions.HasSystem(type, "createdAtUtc"));
        Assert.Empty(ModelDerivedOff.Of(JsonNode.Parse("""{ "adopt": { "entity": "W2Note", "system": { "is-active": "IsActive" } } }""")!.AsObject()));
    }

    // ---- P1 ----

    private const string Vendor = """
        { "adopt": { "entity": "W2VendorPaper", "base": "W2Paper", "write": true,
            "columns": { "paper-no": "PaperNo", "title": "Title", "vendor": "VendorId", "kind": "Kind", "status": { "column": "Status", "values": { "under-review": "UnderReview" } } },
            "system": { "is-active": "IsActive", "created-at": "CreatedDate", "created-by": null, "updated-at": "ModifiedDate", "updated-by": null } },
          "fields": [
            { "slug": "paper-no", "type": "text", "title": { "fa": "شماره", "en": "Number" } },
            { "slug": "title", "type": "text", "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "vendor", "type": "number", "title": { "fa": "سازنده", "en": "Vendor" } },
            { "slug": "kind", "type": "number", "title": { "fa": "نوع", "en": "Kind" } },
            { "slug": "status", "type": "choice", "title": { "fa": "وضعیت", "en": "Status" }, "choices": [ { "slug": "under-review", "title": { "fa": "در بررسی", "en": "Under review" } } ] } ] }
        """;

    private static (RecordType Type, AdoptedTable Table) Registered(string module = "w2vdr")
    {
        var type = ModelRecords.Parse(module, "item", Vendor);
        Assert.Empty(ModelAdoptions.Register(type, Catalog(), Model.Value));
        return (type, ModelAdoptions.TableOf(type.Key)!);
    }

    [Fact]
    public void P1_a_table_per_type_entity_registers_the_view_both_tables_and_the_owner_of_each_column()
    {
        Assert.Empty(Check(Vendor));
        var (type, table) = Registered();
        Assert.Equal("[w2vdr].[item]", table.Table);
        Assert.Equal("[w2vdr].[item]", RecordSql.Quoted(type.Key));
        Assert.Equal(new AdoptedParts("[dbo].[W2VendorPapers]", "[dbo].[W2Papers]", "[W2PaperId]", "[W2PaperId]"), table.Parts);
        Assert.Equal(new[] { "[CreatedDate]", "[IsActive]", "[Kind]", "[ModifiedDate]", "[PaperNo]", "[Title]" }, table.BaseColumns.Order(StringComparer.Ordinal));
        Assert.Equal(("[dbo].[W2Papers]", "[dbo].[W2VendorPapers]", "[dbo].[W2VendorPapers]"),
            (RecordSql.WriteTable(type, "[Title]"), RecordSql.WriteTable(type, "[Status]"), RecordSql.WriteTable(type, "[VendorId]")));
        // the columns keep their names, so every read keeps FROM [view] untouched
        Assert.Equal(("[Title]", "[VendorId]", "[W2PaperId]"), (RecordSql.Column(type, "title"), RecordSql.Column(type, "vendor"), RecordSql.Sys(type, "id")));
    }

    [Fact]
    public void P1_the_view_reads_the_mapped_columns_of_both_tables_joined_on_the_key()
    {
        var sql = ModelAdoptions.ViewSql(Registered().Table);
        Assert.StartsWith("CREATE OR ALTER VIEW [w2vdr].[item] AS SELECT ", sql, StringComparison.Ordinal);
        Assert.EndsWith(" FROM [dbo].[W2VendorPapers] c INNER JOIN [dbo].[W2Papers] b ON b.[W2PaperId] = c.[W2PaperId]", sql, StringComparison.Ordinal);
        foreach (var column in new[] { "c.[W2PaperId]", "b.[PaperNo]", "b.[Title]", "c.[VendorId]", "b.[Kind]", "c.[Status]", "b.[IsActive]", "b.[CreatedDate]", "b.[ModifiedDate]" })
            Assert.Contains(column, sql, StringComparison.Ordinal);
        Assert.DoesNotContain("b.[W2PaperId],", sql, StringComparison.Ordinal);   // the key once, from the child
    }

    [Theory]
    [InlineData("[A] = @p0, [B] = @p1", new[] { "[A] = @p0", "[B] = @p1" })]
    [InlineData("[A] = CASE WHEN [A] = 1 THEN 0 ELSE 1 END, [B] = CAST(N'2026-12-18T10:00:00.0000000' AS datetime2)", new[] { "[A] = CASE WHEN [A] = 1 THEN 0 ELSE 1 END", "[B] = CAST(N'2026-12-18T10:00:00.0000000' AS datetime2)" })]
    [InlineData("[A] = COALESCE([A], 1, 2) , [B] = N'x, ''y'', z'", new[] { "[A] = COALESCE([A], 1, 2)", "[B] = N'x, ''y'', z'" })]
    [InlineData("[A] = 0", new[] { "[A] = 0" })]
    public void P1_a_set_list_splits_at_its_top_level_commas(string set, string[] items) => Assert.Equal(items, RecordSql.SplitSet(set));

    [Fact]
    public void P1_an_update_goes_to_the_table_that_owns_each_column_with_its_own_audit_output()
    {
        var (type, table) = Registered();
        var changes = new Dictionary<string, object?>(StringComparer.Ordinal) { ["title"] = "T", ["status"] = "under-review" };
        var columns = RecordAudit.Columns(type, changes);
        Assert.Equal(new[] { "Title", "Status", "ModifiedDate" }, columns.Select(c => c.Name));
        var set = "[Title] = @p2, [Status] = @p3" + ModelAdoptions.Stamp(type, "@p0");
        var plan = RecordAudit.SplitPlan(table, set, columns);
        Assert.Equal(2, plan.Count);
        Assert.Equal("UPDATE [dbo].[W2VendorPapers] SET [Status] = @p3 OUTPUT INSERTED.[W2PaperId], DELETED.[Status], INSERTED.[Status] WHERE [W2PaperId] IN (", plan[0].Sql);
        Assert.Equal(new[] { 1 }, plan[0].Columns);
        Assert.StartsWith("UPDATE [dbo].[W2Papers] SET [Title] = @p2, [ModifiedDate] = CAST(N'", plan[1].Sql, StringComparison.Ordinal);   // the stamp lands with its column
        Assert.EndsWith(" OUTPUT INSERTED.[W2PaperId], DELETED.[Title], INSERTED.[Title], DELETED.[ModifiedDate], INSERTED.[ModifiedDate] WHERE [W2PaperId] IN (", plan[1].Sql, StringComparison.Ordinal);
        Assert.Equal(new[] { 0, 2 }, plan[1].Columns);
        // child only and base only: one statement
        Assert.Equal("[dbo].[W2VendorPapers]", Assert.Single(RecordAudit.SplitPlan(table, "[VendorId] = @p2", [])).Table);
        Assert.Equal("[dbo].[W2Papers]", Assert.Single(RecordAudit.SplitPlan(table, "[IsActive] = CASE WHEN [IsActive] = 1 THEN 0 ELSE 1 END", [])).Table);
        // the old and new values of the two statements make one summary: one audit row for the record, as EF wrote one
        Assert.Equal("Title: old -> T | Status: Planned -> UnderReview",
            RecordAudit.Summary(columns.Take(2).ToList(), [("old", "T"), ("Planned", "UnderReview")]));
    }

    [Fact]
    public void P1_an_insert_writes_the_base_row_first_and_hands_its_key_to_the_child_row()
    {
        var (_, table) = Registered();
        var plan = RecordAudit.SplitInsertPlan(table, ["[Title]", "[VendorId]", "[IsActive]", "[CreatedDate]", "[PaperNo]"], ["@p1", "@p2", "1", "NOW", "NEXT"], "@p3", "[PaperNo]");
        Assert.Equal("INSERT INTO [dbo].[W2Papers] ([Title], [IsActive], [CreatedDate], [PaperNo]) OUTPUT INSERTED.[W2PaperId], INSERTED.[PaperNo] VALUES (@p1, 1, NOW, NEXT);", plan.BaseSql);
        Assert.Equal("INSERT INTO [dbo].[W2VendorPapers] ([W2PaperId], [VendorId]) VALUES (@p3, @p2);", plan.ChildSql);
        Assert.Equal("base", plan.NumberFrom);
        var childOnly = RecordAudit.SplitInsertPlan(table, ["[VendorId]"], ["@p1"], "@p2");
        Assert.Equal("INSERT INTO [dbo].[W2Papers] OUTPUT INSERTED.[W2PaperId] DEFAULT VALUES;", childOnly.BaseSql);
        Assert.Null(childOnly.NumberFrom);
    }

    [Fact]
    public void P1_a_required_base_column_that_is_not_mapped_is_reported_and_a_wrong_base_is_refused()
    {
        var unmapped = ModelRecords.Parse("w2vdr", "narrow", Vendor.Replace("\"kind\": \"Kind\", ", "", StringComparison.Ordinal).Replace("{ \"slug\": \"kind\", \"type\": \"number\", \"title\": { \"fa\": \"نوع\", \"en\": \"Kind\" } },", "", StringComparison.Ordinal));
        Assert.Contains(ModelAdoptions.Register(unmapped, Catalog(), Model.Value), p => p.Contains("base column 'Kind' is required and not mapped", StringComparison.Ordinal));
        Assert.NotNull(ModelAdoptions.TableOf(unmapped.Key));   // it still reads
        // base must be the mapped base type of the entity, in the catalog
        Assert.Contains(Check(Vendor.Replace("\"base\": \"W2Paper\"", "\"base\": \"W2Note\"", StringComparison.Ordinal)), e => e.Pointer == "/adopt/base" && e.Code == "unknown-entity");
        Assert.Contains(Check(Vendor.Replace("\"base\": \"W2Paper\"", "\"base\": \"W2VendorPaper\"", StringComparison.Ordinal)), e => e.Pointer == "/adopt/base");
        var wrong = ModelRecords.Parse("w2vdr", "wrong", Vendor.Replace("\"base\": \"W2Paper\"", "\"base\": \"W2Note\"", StringComparison.Ordinal));
        Assert.Contains(ModelAdoptions.Register(wrong, Catalog(), Model.Value), p => p.Contains("is not the mapped base entity", StringComparison.Ordinal));
    }

    [Fact]
    public void P1_a_model_without_base_keeps_its_table_and_one_statement()
    {
        var type = ModelRecords.Parse("w2note", "plain", Note("\"is-active\": null, \"created-at\": \"CreatedDate\", \"created-by\": null, \"updated-at\": null, \"updated-by\": null"));
        Assert.Empty(ModelAdoptions.Register(type, Catalog(), Model.Value));
        var table = ModelAdoptions.TableOf(type.Key)!;
        Assert.Equal(("[dbo].[W2Notes]", (AdoptedParts?)null), (table.Table, table.Parts));
        Assert.Equal("[dbo].[W2Notes]", RecordSql.WriteTable(type, "[Text]"));
        Assert.Throws<ArgumentException>(() => RecordAudit.SplitPlan(table, "[Text] = @p0", []));
    }

    // ---- P3 and P4 ----

    private const string Paper = """
        { "adopt": { "entity": "W2Paper", "write": true,
            "columns": { "paper-no": "PaperNo",
              "title":    { "child": "W2PaperText", "key": "W2PaperId", "where": { "LanguageCode": "en" }, "column": "Title" },
              "summary":  { "child": "W2PaperText", "key": "W2PaperId", "where": { "LanguageCode": "en" }, "column": "Summary" },
              "title-fa": { "child": "W2PaperText", "key": "W2PaperId", "where": { "LanguageCode": "fa" }, "column": "Title" },
              "related":  { "links": "W2PaperLink", "key": "W2PaperId", "value": "OtherPaperId", "exceptSelf": true, "set": { "Kind": "see-also" } } },
            "system": { "is-active": "IsActive", "created-at": "CreatedDate", "created-by": null, "updated-at": "ModifiedDate", "updated-by": null } },
          "fields": [
            { "slug": "paper-no", "type": "text", "title": { "fa": "شماره", "en": "Number" } },
            { "slug": "title", "type": "text", "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "summary", "type": "text", "title": { "fa": "خلاصه", "en": "Summary" } },
            { "slug": "title-fa", "type": "text", "title": { "fa": "عنوان فارسی", "en": "Persian title" } },
            { "slug": "related", "type": "text", "title": { "fa": "مرتبط", "en": "Related" } } ] }
        """;

    private static (RecordType Type, AdoptedTable Table) Papers()
    {
        var type = ModelRecords.Parse("w2help", "paper", Paper);
        Assert.Empty(ModelAdoptions.Register(type, Catalog(), Model.Value));
        return (type, ModelAdoptions.TableOf(type.Key)!);
    }

    [Fact]
    public void P3_a_side_row_field_reads_as_a_sub_select_bound_to_the_records_key()
    {
        Assert.Empty(Check(Paper));
        var (type, _) = Papers();
        Assert.Equal("(SELECT TOP (1) c.[v] FROM (SELECT [W2PaperId] AS [k], [LanguageCode] AS [w0], [Title] AS [v] FROM [dbo].[W2PaperTexts]) c WHERE c.[k] = [W2PaperId] AND c.[w0] = N'fa')",
            RecordSql.Column(type, "title-fa"));
        // it is searched like any text column
        var parameters = new List<object?>();
        var filter = new RecordFilter(type, parameters);
        filter.Search("pump", ["title"]);
        Assert.Contains("c.[w0] = N'en') LIKE @p0 ESCAPE", filter.Sql, StringComparison.Ordinal);
    }

    [Fact]
    public void P3_the_fields_of_one_side_row_are_written_together_update_first_insert_when_there_was_none()
    {
        var (type, table) = Papers();
        var written = new Dictionary<string, object?>(StringComparer.Ordinal) { ["paper-no"] = "P-1", ["title"] = "Pump", ["summary"] = "About pumps", ["title-fa"] = "پمپ" };
        // the record's own row leaves the side fields out
        Assert.Empty(ModelAdoptions.WriteColumns(type, "title", "Pump"));
        Assert.Equal(new[] { "PaperNo", "ModifiedDate" }, RecordAudit.Columns(type, written).Select(c => c.Name));
        var statements = RecordSideRows.ChildStatements(type, table, 7, written);
        Assert.Equal(4, statements.Count);   // two side rows (en, fa): an update and its insert each
        Assert.Equal("UPDATE [dbo].[W2PaperTexts] SET [Title] = @p1, [Summary] = @p2 OUTPUT INSERTED.[W2PaperTextId], DELETED.[Title], INSERTED.[Title], DELETED.[Summary], INSERTED.[Summary] WHERE [W2PaperId] = @p0 AND [LanguageCode] = N'en';",
            statements[0].Sql);
        Assert.Equal(new object?[] { 7, "Pump", "About pumps" }, statements[0].Parameters);
        Assert.Equal(("W2PaperText", false), (statements[0].Entity, statements[0].OnlyIfNone));
        Assert.True(statements[1].OnlyIfNone);
        // the new row: the key, the fixed value, the fields, and the other required columns as a new entity has them (the time: now)
        Assert.Equal("INSERT INTO [dbo].[W2PaperTexts] ([W2PaperId], [LanguageCode], [Title], [Summary], [WrittenAt]) OUTPUT INSERTED.[W2PaperTextId] VALUES (@p0, N'en', @p1, @p2, @p3);", statements[1].Sql);
        Assert.IsType<DateTime>(statements[1].Parameters[3]);
        Assert.Contains("[LanguageCode] = N'fa'", statements[2].Sql, StringComparison.Ordinal);
        Assert.Equal("INSERT INTO [dbo].[W2PaperTexts] ([W2PaperId], [LanguageCode], [Title], [Summary], [WrittenAt]) OUTPUT INSERTED.[W2PaperTextId] VALUES (@p0, N'fa', @p1, @p2, @p3);", statements[3].Sql);
        Assert.Equal("", statements[3].Parameters[2]);   // Summary was not posted for fa: a new row takes the entity's own empty text
        // a write that names no side field plans nothing
        Assert.False(RecordSideRows.Any(type, new Dictionary<string, object?> { ["paper-no"] = "P-2" }));
        Assert.Empty(RecordSideRows.ChildStatements(type, table, 7, new Dictionary<string, object?> { ["paper-no"] = "P-2" }));
    }

    public static TheoryData<string, string> BadSideFields => new()
    {
        { Paper.Replace("{ \"slug\": \"title\", \"type\": \"text\",", "{ \"slug\": \"title\", \"type\": \"text\", \"unique\": true,", StringComparison.Ordinal), "/adopt/columns/title" },
        { Paper.Replace("{ \"slug\": \"title\", \"type\": \"text\",", "{ \"slug\": \"title\", \"type\": \"text\", \"numbering\": \"P-{seq:4}\",", StringComparison.Ordinal), "/adopt/columns/title" },
        { Paper.Replace("\"where\": { \"LanguageCode\": \"fa\" }, ", "\"where\": { }, ", StringComparison.Ordinal), "/adopt/columns/title-fa/where" },   // a where that is given names 1 to 3 values
        { Paper.Replace("\"column\": \"Summary\" }", "\"column\": \"Summary\", \"values\": { } }", StringComparison.Ordinal), "/adopt/columns/summary/values" },
        { Paper.Replace("{ \"slug\": \"related\", \"type\": \"text\",", "{ \"slug\": \"related\", \"type\": \"number\",", StringComparison.Ordinal), "/adopt/columns/related" },
        { Paper.Replace("\"value\": \"OtherPaperId\"", "\"value\": \"W2PaperId\"", StringComparison.Ordinal), "/adopt/columns/related" },
        { Paper.Replace("\"fields\": [", "\"unique\": [ { \"fields\": [\"related\"] } ], \"fields\": [", StringComparison.Ordinal), "/adopt/columns/related" },
    };

    [Theory]
    [MemberData(nameof(BadSideFields))]
    public void P3_P4_a_use_a_side_field_cannot_have_is_refused(string payload, string pointer) => Assert.Contains(Check(payload), e => e.Pointer == pointer);

    [Fact]
    public void P3_an_unknown_side_entity_or_property_is_reported_at_start()
    {
        var type = ModelRecords.Parse("w2help", "broken", Paper.Replace("\"child\": \"W2PaperText\", \"key\": \"W2PaperId\", \"where\": { \"LanguageCode\": \"fa\" }", "\"child\": \"W2Nothing\", \"key\": \"W2PaperId\", \"where\": { \"LanguageCode\": \"fa\" }", StringComparison.Ordinal));
        Assert.Contains(ModelAdoptions.Register(type, Catalog(), Model.Value), p => p.Contains("'W2Nothing' (the field 'title-fa') is not a mapped entity", StringComparison.Ordinal));
        Assert.Null(ModelAdoptions.TableOf(type.Key));   // unresolved: its reads fail closed
    }

    [Fact]
    public void P4_a_link_list_reads_the_linked_ids_in_ascending_order()
    {
        var (type, _) = Papers();
        Assert.Equal("(SELECT STRING_AGG(CAST(l.[v] AS nvarchar(20)), N',') WITHIN GROUP (ORDER BY l.[v]) FROM (SELECT [W2PaperId] AS [k], [OtherPaperId] AS [v] FROM [dbo].[W2PaperLinks]) l WHERE l.[k] = [W2PaperId])",
            RecordSql.Column(type, "related"));
    }

    [Theory]
    [InlineData("3, 12,7", new[] { 3, 7, 12 })]
    [InlineData("", new int[0])]
    [InlineData(null, new int[0])]
    [InlineData("5,5, 5", new[] { 5 })]
    [InlineData("9,4", new[] { 4 })]                 // 9 is the record itself (exceptSelf)
    [InlineData("x, 2, -3, 0, 1.5, 4", new[] { 2, 4 })]
    public void P4_the_posted_list_is_parsed_to_distinct_whole_ids_without_the_record_itself(string? posted, int[] ids)
        => Assert.Equal(ids, Papers().Table.Links["related"].Ids(posted, 9));

    [Fact]
    public void P4_a_posted_list_replaces_the_link_rows_and_a_list_not_posted_leaves_them()
    {
        var (_, table) = Papers();
        var statements = RecordSideRows.LinkStatements(table, 9, new Dictionary<string, object?> { ["related"] = "12, 3" });
        Assert.Equal(new[]
        {
            "DELETE FROM [dbo].[W2PaperLinks] WHERE [W2PaperId] = @p0 AND [OtherPaperId] IS NOT NULL;",
            "INSERT INTO [dbo].[W2PaperLinks] ([W2PaperId], [OtherPaperId], [Kind]) VALUES (@p0, @p1, N'see-also');",
            "INSERT INTO [dbo].[W2PaperLinks] ([W2PaperId], [OtherPaperId], [Kind]) VALUES (@p0, @p1, N'see-also');",
        }, statements.Select(s => s.Sql));
        Assert.Equal(new object?[] { 9, 3 }, statements[1].Parameters);
        Assert.Equal(new object?[] { 9, 12 }, statements[2].Parameters);
        Assert.Single(RecordSideRows.LinkStatements(table, 9, new Dictionary<string, object?> { ["related"] = "" }));   // an empty list: the links are removed
        Assert.Empty(RecordSideRows.LinkStatements(table, 9, new Dictionary<string, object?> { ["paper-no"] = "P-1" }));
    }

    [Fact]
    public void P4_linkedFrom_and_linkedTo_filter_by_the_link_rows_of_a_record()
    {
        var (type, _) = Papers();
        var parameters = new List<object?>();
        var filter = new RecordFilter(type, parameters);
        filter.Fixed(JsonNode.Parse("""{ "id": { "linkedFrom": { "model": "w2help.paper", "field": "related", "id": "9" } } }""")!.AsObject(), "u");
        Assert.Equal(" WHERE [W2PaperId] IN (SELECT l.[OtherPaperId] FROM [dbo].[W2PaperLinks] l WHERE l.[W2PaperId] = @p0)", filter.Sql);
        Assert.Equal(new object?[] { 9 }, parameters);

        parameters = [];
        filter = new RecordFilter(type, parameters);
        filter.Fixed(JsonNode.Parse("""{ "id": { "linkedTo": { "model": "w2help.paper", "field": "related", "id": { "match": { "paper-no": "P-1" } } } } }""")!.AsObject(), "u");
        Assert.Equal(" WHERE [W2PaperId] IN (SELECT l.[W2PaperId] FROM [dbo].[W2PaperLinks] l WHERE l.[OtherPaperId] = (SELECT TOP (1) [W2PaperId] FROM [dbo].[W2Papers] WHERE [PaperNo] = @p0))", filter.Sql);
        Assert.Equal(new object?[] { "P-1" }, parameters);

        // a model without that link list, or an id that is no whole number, keeps no row
        Assert.Equal("1 = 0", RecordWhere.LinkedSql("[X]", JsonNode.Parse("""{ "model": "w2help.paper", "field": "nope", "id": "9" }""")!.AsObject(), true, _ => "@p"));
        Assert.Equal("1 = 0", RecordWhere.LinkedSql("[X]", JsonNode.Parse("""{ "model": "w2help.paper", "field": "related", "id": "nine" }""")!.AsObject(), true, _ => "@p"));
    }

    [Fact]
    public void P3_a_side_table_with_one_row_per_record_names_no_where_and_the_key_alone_picks_the_row()
    {
        // SCRUM-1250 (wave 2, Help): a one-to-one extension table (the standard record of a help article)
        var json = Paper.Replace("\"summary\":  { \"child\": \"W2PaperText\", \"key\": \"W2PaperId\", \"where\": { \"LanguageCode\": \"en\" }, \"column\": \"Summary\" }",
            "\"summary\":  { \"child\": \"W2PaperText\", \"key\": \"W2PaperId\", \"column\": \"Summary\" }", StringComparison.Ordinal);
        Assert.NotEqual(Paper, json);
        Assert.Empty(Check(json));
        var type = ModelRecords.Parse("w2help", "single", json);
        Assert.Empty(ModelAdoptions.Register(type, Catalog(), Model.Value));
        Assert.Equal("(SELECT TOP (1) c.[v] FROM (SELECT [W2PaperId] AS [k], [Summary] AS [v] FROM [dbo].[W2PaperTexts]) c WHERE c.[k] = [W2PaperId])", RecordSql.Column(type, "summary"));
        var statements = RecordSideRows.ChildStatements(type, ModelAdoptions.TableOf(type.Key)!, 7, new Dictionary<string, object?>(StringComparer.Ordinal) { ["summary"] = "About pumps" });
        Assert.Equal(2, statements.Count);   // its own row: an update, and the insert when there was none
        Assert.EndsWith("WHERE [W2PaperId] = @p0;", statements[0].Sql, StringComparison.Ordinal);
        Assert.StartsWith("INSERT INTO [dbo].[W2PaperTexts] ([W2PaperId], [Summary]", statements[1].Sql, StringComparison.Ordinal);
    }
}
