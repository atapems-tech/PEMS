using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1418: a field of its own in an adopted table, and a type change that keeps every old value: the plan and its SQL, the definition check, the words before a publish and the undo.</summary>
public sealed class FieldChangeTests
{
    private const string Item = """
        { "fields": [ { "slug": "due", "type": "text", "maxLength": 40, "title": { "fa": "سررسید", "en": "Due" } } ], "indexes": [ { "fields": ["due"] } ] }
        """;

    private const string Visit = """
        { "adopt": { "table": { "name": "Visits", "key": "VisitId" }, "columns": { "title": "Title", "held-on": "HeldOn" }, "write": true,
                     "system": { "is-active": "IsActive", "created-at": "CreatedDate", "created-by": null, "updated-at": null, "updated-by": null } },
          "fields": [
            { "slug": "title", "type": "text", "maxLength": 200, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "held-on", "type": "text", "maxLength": 50, "title": { "fa": "تاریخ", "en": "Held on" } } ] }
        """;

    private static JsonObject Json(string payload) => (JsonObject)JsonNode.Parse(payload)!;

    private static JsonObject With(string payload, Action<JsonObject> change)
    {
        var root = Json(payload);
        change(root);
        return root;
    }

    private static JsonObject Field(JsonObject root, string slug) => ((JsonArray)root["fields"]!).OfType<JsonObject>().Single(f => (string?)f["slug"] == slug);

    /// <summary>The field due as a number; <paramref name="values"/> null: nobody said what becomes of its values.</summary>
    private static JsonObject Number(string? values) => With(Item, root =>
    {
        Field(root, "due")["type"] = "number";
        Field(root, "due").Remove("maxLength");
        if (values is not null) root["changed"] = Json($$"""{ "due": { "from": "text", "values": "{{values}}" } }""");
    });

    private static JsonObject Dated(string values = "convert") => With(Visit, root =>
    {
        Field(root, "held-on")["type"] = "date";
        ((JsonObject)root["adopt"]!["columns"]!).Remove("held-on");
        root["changed"] = Json($$"""{ "held-on": { "from": "HeldOn", "type": "text", "values": "{{values}}" } }""");
    });

    private static ExistingTable Existing(params (string Name, string Type)[] columns)
        => new(columns.Append(("record-key", "nvarchar(100)")).ToDictionary(c => c.Item1, c => c.Item2, StringComparer.OrdinalIgnoreCase), new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ux-record-key", "ix-due" });

    private static ModelTable Table(JsonObject payload) => ModelTable.Parse("qa", "item", payload, 2);

    private static ModelTable Adopted(JsonObject payload) => Table(payload) with
    {
        Store = new AdoptedTable("[dbo].[Visits]", new Dictionary<string, string> { ["id"] = "[VisitId]", ["title"] = "[Title]", ["held-on"] = "[HeldOn]" }),
    };

    private static List<string> Steps(IReadOnlyList<SchemaChange> changes) => changes.Select(c => c.Change).ToList();

    private static IReadOnlyList<DefinitionFieldError> Check(JsonObject payload) => new ModelDefinitionKind(new EntityCatalog()).Validate(payload.ToJsonString(), new DefinitionLimits());

    // ---- a field of its own in an adopted table

    [Fact]
    public void An_adopted_model_adds_only_the_columns_of_its_own_fields()
    {
        var place = With(Visit, root => ((JsonArray)root["fields"]!).Add(Json("""{ "slug": "place", "type": "text", "maxLength": 40, "title": { "fa": "مکان", "en": "Place" } }""")));
        Assert.Empty(Check(place));
        var existing = Existing(("VisitId", "int"), ("Title", "nvarchar(200)"), ("HeldOn", "nvarchar(50)"), ("Place", "int"));   // an old column may have the same name
        var change = Assert.Single(ModelSchemaPlanner.Plan(Adopted(place), existing).Changes);
        Assert.Equal(("add-column", "ALTER TABLE [dbo].[Visits] ADD [x-place] nvarchar(40) NULL;"), (change.Change, change.Sql));
        Assert.Empty(ModelSchemaPlanner.Plan(Adopted(place), Existing(("VisitId", "int"), ("x-place", "nvarchar(40)"))).Changes);
        Assert.Empty(ModelSchemaPlanner.Plan(Adopted(Json(Visit)), existing).Changes);   // every field mapped: as before
    }

    [Fact]
    public void A_field_of_its_own_waits_until_the_table_has_its_column()
    {
        var place = With(Visit, root => ((JsonArray)root["fields"]!).Add(Json("""{ "slug": "place", "type": "number", "title": { "fa": "مکان", "en": "Place" } }""")));
        var type = ModelRecords.Parse("fieldchangeqa", "visit", place);
        var model = new Microsoft.EntityFrameworkCore.ModelBuilder().FinalizeModel();
        Assert.Empty(ModelAdoptions.Register(type, new EntityCatalog(), model, new HashSet<string>()));
        Assert.True(ModelAdoptions.Waits(type, "place"));
        Assert.Contains("NULL", RecordSql.Column(type, "place"), StringComparison.Ordinal);
        Assert.Empty(ModelAdoptions.WriteColumns(type, "place", 3));
        Assert.Null(RecordWrites.CheckRequired(type, null, new Dictionary<string, object?> { ["title"] = "A" }, false));
        Assert.False(RecordWrites.CheckRequired(type, null, new Dictionary<string, object?> { ["title"] = "A", ["place"] = 3 }, false)!.Ok);   // refused, not lost

        Assert.Empty(ModelAdoptions.Register(type, new EntityCatalog(), model, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "[dbo].[Visits].[x-place]" }));
        Assert.False(ModelAdoptions.Waits(type, "place"));
        Assert.Equal("[x-place]", RecordSql.Column(type, "place"));
        Assert.Equal(new (string, object?)[] { ("[x-place]", 3) }, ModelAdoptions.WriteColumns(type, "place", 3).ToArray());
    }

    /// <summary>A field that comes with the product and was meant to read an old column must name it: without an entry it would get an empty column of its own.</summary>
    [Fact]
    public void Every_field_of_a_shipped_adopted_model_names_its_old_column()
    {
        var adopted = ShippedDefinitions.All("model").Select(d => (d.Key, Type: ModelRecords.Parse("qa", "item", ShippedDefinitions.Payload("model", d.Key))))
            .Where(m => m.Type.Adopt is not null).ToList();
        Assert.NotEmpty(adopted);
        Assert.Empty(adopted.SelectMany(m => m.Type.Fields.Where(f => m.Type.Adopt!.IsOwn(f.Name)).Select(f => $"{m.Key} {f.Name}")));
    }

    // ---- a type change

    [Fact]
    public void Without_a_declaration_the_column_is_kept_and_the_plan_says_so()
    {
        var (changes, problems) = ModelSchemaPlanner.Plan(Table(Number(null)), Existing(("due", "nvarchar(40)")));
        Assert.Empty(changes);
        Assert.Contains("storage.changed", Assert.Single(problems), StringComparison.Ordinal);
    }

    [Fact]
    public void A_declared_change_archives_the_column_and_fills_a_new_one()
    {
        var existing = Existing(("due", "nvarchar(40)")) with { IndexColumns = [("ix-due", "due")] };
        var (changes, problems) = ModelSchemaPlanner.Plan(Table(Number("convert")), existing);
        Assert.Empty(problems);
        Assert.Equal(["drop-index", "rename-column", "add-column", "fill-column", "add-index"], Steps(changes));
        Assert.Contains("sp_rename N'[qa].[item].[due]', N'due~1', N'COLUMN'", changes[1].Sql, StringComparison.Ordinal);
        Assert.Contains("ADD [due] int NULL", changes[2].Sql, StringComparison.Ordinal);
        Assert.Contains("t.[due~1]", changes[3].Sql, StringComparison.Ordinal);
        Assert.NotNull(changes[3].Count);
        Assert.False(Slug.IsValid("due~1"));   // so no field can ever take the name of an archive
        Assert.Equal(["drop-index", "rename-column", "add-column", "add-index"], Steps(ModelSchemaPlanner.Plan(Table(Number("empty")), existing).Changes));
        Assert.DoesNotContain(changes, c => c.Sql.Contains("DROP COLUMN", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void A_change_that_was_made_is_not_made_again_and_a_change_back_reads_the_archive()
    {
        var done = Existing(("due", "int"), ("due~1", "nvarchar(40)")) with { Types = new Dictionary<string, string> { ["due"] = "number", ["due~1"] = "text" }, IndexColumns = [("ix-due", "due")] };
        Assert.Empty(ModelSchemaPlanner.Plan(Table(Number("convert")), done).Changes);

        var back = With(Item, root => root["changed"] = Json("""{ "due": { "from": "number", "values": "convert" } }"""));
        var changes = ModelSchemaPlanner.Plan(Table(back), done).Changes;
        Assert.Contains("N'due~2'", changes.Single(c => c.Change == "rename-column").Sql, StringComparison.Ordinal);
        var fill = changes.Single(c => c.Change == "fill-column").Sql;
        var current = fill.IndexOf("t.[due~2]", StringComparison.Ordinal);
        Assert.True(current > 0 && fill.IndexOf("t.[due~1]", StringComparison.Ordinal) > current);   // the value of today first
    }

    [Fact]
    public void A_wider_column_is_still_widened_in_place()
    {
        var wide = With(Item, root => { Field(root, "due")["maxLength"] = 90; root["changed"] = Json("""{ "due": { "from": "text", "values": "convert" } }"""); });
        Assert.Equal(["widen-column"], Steps(ModelSchemaPlanner.Plan(Table(wide), Existing(("due", "nvarchar(40)"))).Changes));
    }

    [Fact]
    public void An_old_column_of_an_adopted_table_is_never_changed_but_for_a_default()
    {
        var existing = Existing(("VisitId", "int"), ("HeldOn", "nvarchar(50)")) with
        {
            OldTypes = new Dictionary<string, string> { ["held-on"] = "nvarchar(50)" }, Required = [new RequiredColumn("held-on", "[dbo].[Visits]", "[HeldOn]", "nvarchar", false)],
        };
        var changes = ModelSchemaPlanner.Plan(Adopted(Dated()), existing).Changes;
        Assert.Equal(["add-default", "add-column", "fill-column"], Steps(changes));
        Assert.Equal("ALTER TABLE [dbo].[Visits] ADD DEFAULT (N'') FOR [HeldOn];", changes[0].Sql);
        Assert.Contains("ADD [x-held-on] date NULL", changes[1].Sql, StringComparison.Ordinal);
        Assert.Contains("SELECT [VisitId] AS [key], [HeldOn] AS [value] FROM [dbo].[Visits]", changes[2].Sql, StringComparison.Ordinal);

        var keyed = ModelSchemaPlanner.Plan(Adopted(Dated()), existing with { Required = [new RequiredColumn("held-on", "[dbo].[Visits]", "[HeldOn]", "nvarchar", true)] }).Changes;
        Assert.Contains(" | ", Assert.Single(keyed).Refusal, StringComparison.Ordinal);   // a key takes no made-up value: refused in both languages
    }

    [Fact]
    public void Another_kind_of_value_never_becomes_a_person_or_a_file()
    {
        ModelField Of(string type) => new("a", type, null, false, 18, 2);
        foreach (var type in new[] { "user", "file", "status", "reference" })
        {
            Assert.StartsWith("CAST(NULL", FieldConversion.To(Of(type), "v.[v0]", "text", null), StringComparison.Ordinal);
            Assert.StartsWith("CAST(NULL", FieldConversion.To(Of(type), "v.[v0]", null, null), StringComparison.Ordinal);
            Assert.Contains("v.[v0]", FieldConversion.To(Of(type), "v.[v0]", type, null), StringComparison.Ordinal);
        }
        Assert.StartsWith("CAST(NULL", FieldConversion.To(Of("lookup"), "v.[v0]", "text", null), StringComparison.Ordinal);   // no such table, so no id fits
        Assert.Contains("[dbo].[Places]", FieldConversion.To(Of("lookup"), "v.[v0]", "text", ("[dbo].[Places]", "[Id]")), StringComparison.Ordinal);
    }

    // ---- the definition check

    [Fact]
    public void A_right_declaration_is_accepted()
    {
        Assert.Empty(Check(Number("convert")));
        Assert.Empty(Check(Dated()));
    }

    [Theory]
    [InlineData("""{ "due": { "from": "text" } }""", "/changed/due/values")]
    [InlineData("""{ "due": { "from": "text", "values": "keep" } }""", "/changed/due/values")]
    [InlineData("""{ "due": { "values": "empty" } }""", "/changed/due/from")]
    [InlineData("""{ "due": { "from": "DueText", "values": "empty" } }""", "/changed/due/from")]
    [InlineData("""{ "due": { "from": "text", "values": "empty", "drop": true } }""", "/changed/due/drop")]
    [InlineData("""{ "due": "text" }""", "/changed/due")]
    [InlineData("""{ "other": { "from": "text", "values": "empty" } }""", "/changed/other")]
    [InlineData("""[]""", "/changed")]
    public void A_wrong_declaration_is_refused_at_the_pointer(string changed, string pointer)
        => Assert.Contains(Check(With(Item, root => root["changed"] = JsonNode.Parse(changed))), e => e.Pointer == pointer);

    [Fact]
    public void A_changed_field_no_longer_names_its_old_column()
        => Assert.Contains(Check(With(Visit, root => root["changed"] = Json("""{ "held-on": { "from": "HeldOn", "values": "empty" } }"""))), e => e.Pointer == "/changed/held-on" && e.Code == "overlap" && e.MessageFa is not null);

    [Fact]
    public void The_head_of_a_model_holds_the_declaration_of_its_storage()
    {
        var stored = """{ "model": { "module": "qa", "slug": "item" }, "fields": [ { "slug": "due", "type": "number", "title": { "fa": "سررسید", "en": "Due" } } ], "storage": { "changed": { "due": { "from": "text", "values": "convert" } } } }""";
        var head = Json(DefinitionSections.HeadOf("model", "qa.item", stored)!);
        Assert.Equal("text", (string?)head["changed"]!["due"]!["from"]);
    }

    // ---- the words before a publish

    [Theory]
    [InlineData("convert", "taken over")]
    [InlineData("empty", "starts empty")]
    [InlineData(null, "keeps the old column")]
    public void The_impact_says_in_plain_words_what_becomes_of_the_values(string? values, string words)
    {
        var item = Assert.Single(DefinitionCompatibility.Analyze("model", Item, Number(values).ToJsonString()));
        Assert.Equal(("warning", "/fields/due/type"), (item.Severity, item.Path));
        Assert.Contains(words, item.Message, StringComparison.Ordinal);
        Assert.NotEqual(item.Message, item.MessageFa);
        Assert.Empty(DefinitionCompatibility.Analyze("model", Item, Item));
    }

    // ---- the undo of a change set

    /// <summary>The head of the model after the undo of a change set that published <paramref name="mine"/> over <paramref name="before"/>.</summary>
    private static JsonObject Undone(string before, JsonObject mine)
        => Json(DefinitionSections.HeadOf("model", "qa.item", ChangeSetService.RetireNewFields(Stored(Json(before)), Stored(mine))!)!);

    private static string Stored(JsonObject head)
    {
        var storage = new JsonObject(new[] { "adopt", "changed", "indexes" }.Where(head.ContainsKey).Select(name => KeyValuePair.Create(name, head[name]?.DeepClone())));
        return new JsonObject { ["fields"] = head["fields"]!.DeepClone(), ["storage"] = storage }.ToJsonString();
    }

    [Fact]
    public void An_undo_changes_the_type_back_with_its_values()
    {
        var undone = Undone(Item, Number("convert"));
        Assert.Equal("text", (string?)Field(undone, "due")["type"]);
        Assert.Equal(("number", "convert"), ((string?)undone["changed"]!["due"]!["from"], (string?)undone["changed"]!["due"]!["values"]));
        Assert.Empty(Check(undone));
    }

    [Fact]
    public void An_undo_over_an_adopted_table_keeps_what_was_entered_since()
    {
        var undone = Undone(Visit, Dated());
        Assert.False(((JsonObject)undone["adopt"]!["columns"]!).ContainsKey("held-on"));   // the old column does not have it
        Assert.Equal(("HeldOn", "text"), ((string?)undone["changed"]!["held-on"]!["from"], (string?)undone["changed"]!["held-on"]!["type"]));
        Assert.Empty(Check(undone));
        var existing = Existing(("VisitId", "int"), ("HeldOn", "nvarchar(50)"), ("x-held-on", "date")) with
        {
            Types = new Dictionary<string, string> { ["x-held-on"] = "date" }, OldTypes = new Dictionary<string, string> { ["held-on"] = "nvarchar(50)" },
        };
        var changes = ModelSchemaPlanner.Plan(Adopted(undone), existing).Changes;
        Assert.Equal(["rename-column", "add-column", "fill-column"], Steps(changes));
        Assert.Contains("t.[x-held-on~1]", changes[2].Sql, StringComparison.Ordinal);
        Assert.Contains("o.[value]", changes[2].Sql, StringComparison.Ordinal);
    }

    // ---- two models over one table

    [Fact]
    public async Task Two_models_over_one_table_agree_on_the_type_of_a_shared_field()
    {
        using var db = PemsDbContextFactory.CreateInMemory("field-change-" + Guid.NewGuid());
        RecordWhere.UseModel(db.Model);
        string With(string type) => FieldChangeTests.With(Visit, root => ((JsonArray)root["fields"]!).Add(Json($$"""{ "slug": "place", "type": "{{type}}", "title": { "fa": "مکان", "en": "Place" } }"""))).ToJsonString();
        var check = new OwnColumnCheck(new EntityCatalog(), new StubDefinitionStore(new PublishedDefinition("model", "qa.visit", "core", 1, With("text"), "h")));
        Assert.Empty(await check.CheckAsync("core", "qa.trip", With("text")));
        Assert.Empty(await check.CheckAsync("core", "qa.visit", With("number")));   // its own change
        var error = Assert.Single(await check.CheckAsync("core", "qa.trip", With("number")));
        Assert.Equal("/fields/2", error.Pointer);
        Assert.Contains("qa.visit", error.MessageFa, StringComparison.Ordinal);
    }
}
