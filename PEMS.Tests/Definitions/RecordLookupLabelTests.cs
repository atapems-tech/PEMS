using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2, batch A; P6): what the label of a lookup may be beyond one name: a template over the target row, one label per language, more columns of the target, the visible flag,
/// and the Persian twin a model's text field names. A lookup with a plain label is checked and read as before.
/// </summary>
public sealed class RecordLookupLabelTests
{
    public class W2Person
    {
        public int W2PersonId { get; set; }
        public string FirstName { get; set; } = "";
        public string LastName { get; set; } = "";
        public string? NationalCode { get; set; }
    }

    private static EntityCatalog Catalog() => new EntityCatalog().Add<W2Person>("W2PersonId", b => b.Read("W2.Read").Readable("FirstName", "LastName"));

    private static List<DefinitionFieldError> Checked(string lookups)
    {
        var errors = new List<DefinitionFieldError>();
        RecordLookups.Check(new JsonObject { ["lookups"] = JsonNode.Parse(lookups) }, ["assigned-to", "status", "title"], "fields", errors);
        return errors;
    }

    [Theory]
    [InlineData("""[ { "name": "assigneeName", "field": "assigned-to", "label": "FullName" } ]""", true)]                                  // as before
    [InlineData("""[ { "name": "assigneeName", "field": "assigned-to", "label": "name-fa" } ]""", true)]
    [InlineData("""[ { "name": "statusName", "field": "status" } ]""", true)]
    [InlineData("""[ { "name": "assigneeName", "field": "assigned-to", "label": "{FirstName} {LastName}" } ]""", true)]
    [InlineData("""[ { "name": "spaceName", "field": "assigned-to", "label": "{key} - {title-fa}" } ]""", true)]
    [InlineData("""[ { "name": "categoryName", "field": "assigned-to", "label": { "fa": "{NameFa}", "en": "{NameEn}" } } ]""", true)]
    [InlineData("""[ { "name": "categoryName", "field": "assigned-to", "label": { "fa": "NameFa" } } ]""", true)]
    [InlineData("""[ { "name": "s", "field": "status", "label": "name", "columns": { "statusCategory": "category", "statusNameFa": "name-fa" }, "visibleAs": "statusVisible" } ]""", true)]
    [InlineData("""[ { "name": "a", "field": "assigned-to", "label": "{First Name}" } ]""", false)]            // not a name
    [InlineData("""[ { "name": "a", "field": "assigned-to", "label": "no placeholder }" } ]""", false)]
    [InlineData("""[ { "name": "a", "field": "assigned-to", "label": "{A} {" } ]""", false)]
    [InlineData("""[ { "name": "a", "field": "assigned-to", "label": { "de": "{Name}" } } ]""", false)]
    [InlineData("""[ { "name": "a", "field": "assigned-to", "label": { } } ]""", false)]
    [InlineData("""[ { "name": "a", "field": "assigned-to", "label": "Name", "columns": { } } ]""", false)]
    [InlineData("""[ { "name": "a", "field": "assigned-to", "label": "Name", "columns": { "title": "Code" } } ]""", false)]   // a field of the rows already
    [InlineData("""[ { "name": "a", "field": "assigned-to", "label": "Name", "columns": { "a": "Code" } } ]""", false)]       // the lookup's own column
    [InlineData("""[ { "name": "a", "field": "assigned-to", "label": "Name", "columns": { "x": "{Code}" } } ]""", false)]
    [InlineData("""[ { "name": "a", "field": "assigned-to", "label": "Name", "visibleAs": "a" } ]""", false)]
    [InlineData("""[ { "name": "a", "field": "assigned-to", "label": "Name", "columns": { "x": "Code" }, "visibleAs": "x" } ]""", false)]
    [InlineData("""[ { "name": "a", "field": "assigned-to", "label": "Name", "visibleAs": "not a name" } ]""", false)]
    public void The_definition_check_takes_a_template_a_label_per_language_columns_and_the_visible_flag(string lookups, bool valid)
        => Assert.Equal(valid, Checked(lookups).Count == 0);

    [Fact]
    public void A_template_is_composed_like_an_entity_label_also_over_slugs()
    {
        var row = new Dictionary<string, object?> { ["FirstName"] = "Sara", ["LastName"] = "Ahmadi", ["key"] = "TSK", ["title-fa"] = "کارها", ["empty"] = "" };
        Assert.Equal(new[] { "FirstName", "LastName" }, RecordLookups.Names("{FirstName} {LastName}"));
        Assert.Equal(new[] { "Name" }, RecordLookups.Names("Name"));
        Assert.Equal("Sara Ahmadi", RecordLookups.Compose("{FirstName} {LastName}", n => row.GetValueOrDefault(n)));
        Assert.Equal("TSK - کارها", RecordLookups.Compose("{key} - {title-fa}", n => row.GetValueOrDefault(n)));
        Assert.Equal("TSK", RecordLookups.Compose("{key} - {empty}", n => row.GetValueOrDefault(n)));        // an empty part drops itself and its joining text
        Assert.Equal("Ahmadi", RecordLookups.Compose("{missing} {LastName}", n => row.GetValueOrDefault(n)));
        Assert.Equal("TSK (TSK)", RecordLookups.Compose("{key} ({key})", n => row.GetValueOrDefault(n)));
        Assert.Null(RecordLookups.Compose("{empty} / {missing}", n => row.GetValueOrDefault(n)));
    }

    [Fact]
    public void A_label_per_language_follows_the_reader()
    {
        var label = JsonNode.Parse("""{ "fa": "{NameFa}", "en": "{NameEn}" }""");
        Assert.Equal("{NameFa}", RecordLookups.LabelFor(label, "fa-IR"));
        Assert.Equal("{NameEn}", RecordLookups.LabelFor(label, "en"));
        Assert.Equal("{NameFa}", RecordLookups.LabelFor(JsonNode.Parse("""{ "fa": "{NameFa}" }"""), "en"));   // the other one when a language is missing
        Assert.Equal("Name", RecordLookups.LabelFor(JsonValue.Create("Name"), "fa"));
        Assert.Equal("", RecordLookups.LabelFor(null, "fa"));
    }

    // ---------- SCRUM-1250 (ERP round 1): labelAccess, from and target ----------

    private const string First = """{ "name": "assignee", "field": "assigned-to", "label": "FullName", "columns": { "departmentId": "DepartmentId" } }""";

    [Theory]
    [InlineData("""{ "name": "a", "field": "assigned-to", "label": "FullName", "labelAccess": "grid" }""", null)]
    [InlineData("""{ "name": "d", "from": "departmentId", "target": "entity:Department", "label": "Name" }""", null)]                      // a column of an earlier lookup
    [InlineData("""{ "name": "d", "from": "assignee", "target": "wq.group", "label": "title", "labelAccess": "grid" }""", null)]            // its label, of a model
    [InlineData("""{ "name": "a", "field": "assigned-to", "label": "FullName", "labelAccess": "model" }""", "/lookups/1/labelAccess")]
    [InlineData("""{ "name": "d", "from": "later", "target": "entity:Department", "label": "Name" }""", "/lookups/1/from")]
    [InlineData("""{ "name": "d", "from": "d", "target": "entity:Department", "label": "Name" }""", "/lookups/1/from")]                    // not itself
    [InlineData("""{ "name": "d", "from": "departmentId", "field": "assigned-to", "target": "entity:Department", "label": "Name" }""", "/lookups/1/from")]
    [InlineData("""{ "name": "d", "from": "departmentId", "label": "Name" }""", "/lookups/1/target")]
    [InlineData("""{ "name": "d", "from": "departmentId", "target": "Department", "label": "Name" }""", "/lookups/1/target")]
    [InlineData("""{ "name": "a", "field": "assigned-to", "target": "entity:Department", "label": "Name" }""", "/lookups/1/target")]       // the field names its target itself
    [InlineData("""{ "name": "d", "from": "departmentId", "target": "entity:Department" }""", "/lookups/1/label")]
    [InlineData("""{ "name": "a", "field": "assigned-to", "label": "FullName", "labelacess": "grid" }""", "/lookups/1/labelacess")]        // a misspelled right is refused, not ignored
    public void A_lookup_names_the_right_of_its_label_and_may_start_at_an_earlier_lookup(string lookup, string? pointer)
        => Assert.Equal(pointer is null ? [] : new[] { pointer }, Checked($"[ {First}, {lookup} ]").Select(e => e.Pointer).ToArray());

    [Fact]
    public void A_chained_lookup_reads_its_id_from_the_column_of_the_earlier_one()
    {
        var type = ModelRecords.Parse("wq", "status", Status);
        var chained = RecordLookups.SourceOf(type, (JsonObject)JsonNode.Parse("""{ "name": "d", "from": "departmentId", "target": "entity:Department", "label": "Name" }""")!)!;
        Assert.Equal(("departmentId", "lookup", "entity:Department"), (chained.Name, chained.Type, chained.Target));
        Assert.Same(type.Field("name"), RecordLookups.SourceOf(type, (JsonObject)JsonNode.Parse("""{ "name": "n", "field": "name" }""")!));
        Assert.Equal(12, RecordLookups.Id("12"));   // a column gives its value as a number or as text
        Assert.Equal(12, RecordLookups.Id(12L));
        Assert.Null(RecordLookups.Id(null));
    }

    private const string Status = """
        { "fields": [
            { "slug": "name", "type": "text", "twin": "name-fa", "title": { "fa": "نام", "en": "Name" } },
            { "slug": "name-fa", "type": "text", "title": { "fa": "نام فارسی", "en": "Persian name" } },
            { "slug": "category", "type": "text", "title": { "fa": "دسته", "en": "Category" } },
            { "slug": "hidden", "type": "text", "read": ["Boss"], "title": { "fa": "پنهان", "en": "Hidden" } } ] }
        """;

    [Fact]
    public void A_models_text_field_names_its_persian_twin()
    {
        var kind = new ModelDefinitionKind(Catalog());
        Assert.Empty(kind.Validate(Status, new DefinitionLimits()));
        var type = ModelRecords.Parse("wq", "status", Status);
        Assert.Equal("name-fa", type.Twin("name")?.Name);
        Assert.Null(type.Twin("name-fa"));
        Assert.Null(type.Twin("category"));   // none named: a model has no twin by default
        // the read: a Persian reader sees the twin when it is not empty, anyone else the field
        var fa = RecordLookups.ValuesSql(type, ["name", "category"], [3, 5], [], null, "fa");
        Assert.Equal("SELECT [id], COALESCE(NULLIF([name-fa], N''), [name]), [category] FROM [wq].[status] WHERE [id] IN (@p0, @p1);", fa.Sql);
        Assert.Equal(new object?[] { 3, 5 }, fa.Parameters);
        Assert.Equal("SELECT [id], [name], [category] FROM [wq].[status] WHERE [id] IN (@p0, @p1);", RecordLookups.ValuesSql(type, ["name", "category"], [3, 5], [], null, "en").Sql);

        foreach (var bad in new[]
                 {
                     Status.Replace("\"twin\": \"name-fa\"", "\"twin\": \"nope\"", StringComparison.Ordinal),          // not a field
                     Status.Replace("\"twin\": \"name-fa\"", "\"twin\": \"name\"", StringComparison.Ordinal),          // itself
                     Status.Replace("{ \"slug\": \"name-fa\", \"type\": \"text\",", "{ \"slug\": \"name-fa\", \"type\": \"number\",", StringComparison.Ordinal),   // not a text
                     Status.Replace("{ \"slug\": \"name-fa\", \"type\": \"text\",", "{ \"slug\": \"name-fa\", \"type\": \"text\", \"twin\": \"category\",", StringComparison.Ordinal),   // a chain
                 })
            Assert.Contains(kind.Validate(bad, new DefinitionLimits()), e => e.Pointer == "/fields/0/twin");
    }

    private static List<Dictionary<string, object?>> Rows() =>
    [
        new() { ["id"] = 1, ["other"] = 10 },     // a visible target
        new() { ["id"] = 2, ["other"] = 11 },     // a target the reader may not see
        new() { ["id"] = 3, ["other"] = 12 },     // a target that does not exist
        new() { ["id"] = 4, ["other"] = null },   // no target
    ];

    [Fact]
    public void A_target_the_reader_may_not_see_reads_empty_and_false_in_the_visible_column()
    {
        var rows = Rows();
        var visible = new Dictionary<int, Dictionary<string, object?>> { [10] = new() { ["key"] = "TSK-1", ["title"] = "Pump", ["category"] = "Done" } };
        RecordLookups.Fill(rows, "other", "otherLabel", "{key} - {title}", new Dictionary<string, string> { ["otherCategory"] = "category" }, "otherVisible", visible, visible, new HashSet<int> { 10, 11 });
        Assert.Equal(new object?[] { "TSK-1 - Pump", null, null, null }, rows.Select(r => r["otherLabel"]));
        Assert.Equal(new object?[] { "Done", null, null, null }, rows.Select(r => r["otherCategory"]));
        Assert.Equal(new object?[] { true, false, true, true }, rows.Select(r => r["otherVisible"]));

        // a reader without the read right of the target: nothing is read, every existing target is hidden
        rows = Rows();
        RecordLookups.Fill(rows, "other", "otherLabel", "title", new Dictionary<string, string>(), "otherVisible", null, null, new HashSet<int> { 10, 11 });
        Assert.All(rows, r => Assert.Null(r["otherLabel"]));
        Assert.Equal(new object?[] { false, false, true, true }, rows.Select(r => r["otherVisible"]));

        // without visibleAs no column is added, and a plain name reads the value itself
        rows = Rows();
        RecordLookups.Fill(rows, "other", "otherLabel", "title", new Dictionary<string, string>(), null, visible, visible, null);
        Assert.Equal("Pump", rows[0]["otherLabel"]);
        Assert.DoesNotContain("otherVisible", rows[0].Keys);
    }

    private static string Task(string lookup) => $$"""
        { "fields": [
            { "slug": "title", "type": "text", "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "assigned-to", "type": "lookup", {{lookup}}, "title": { "fa": "مسئول", "en": "Assignee" } } ] }
        """;

    [Fact]
    public void A_lookup_to_an_entity_may_be_labelled_by_a_template_of_readable_properties()
    {
        var kind = new ModelDefinitionKind(Catalog());
        const string template = "\"target\": \"entity:W2Person\", \"targetLabel\": \"{FirstName} {LastName}\", \"labelWith\": \"model\"";
        Assert.Empty(kind.Validate(Task(template), new DefinitionLimits()));
        Assert.Contains(kind.Validate(Task(template.Replace("{FirstName} {LastName}", "{First Name}", StringComparison.Ordinal)), new DefinitionLimits()), e => e.Pointer == "/fields/1/targetLabel");
        Assert.Contains(kind.Validate(Task(template.Replace("{FirstName} {LastName}", "{first-name}", StringComparison.Ordinal)), new DefinitionLimits()), e => e.Pointer == "/fields/1/targetLabel");

        // the start check: every property the template reads is a readable property of the entity
        var type = ModelRecords.Parse("wq", "task", Task(template));
        Assert.Empty(RecordEntityLookups.Problems(type, Catalog()));
        var secret = ModelRecords.Parse("wq", "task", Task(template.Replace("{LastName}", "{NationalCode}", StringComparison.Ordinal)));
        Assert.Contains(RecordEntityLookups.Problems(secret, Catalog()), p => p.Contains("'NationalCode' is not a readable property of W2Person", StringComparison.Ordinal));
        Assert.Null(RecordEntityLookups.Problem(Catalog(), "W2Person", "FirstName"));   // a plain property, as before
        Assert.NotNull(RecordEntityLookups.Problem(Catalog(), "W2Person", "NationalCode"));

        // labelWith model covers what the field's own targetLabel reads, and nothing more
        var field = type.Field("assigned-to");
        Assert.True(ModelLabelWith.Covers(field, "W2Person", "{FirstName} {LastName}"));
        Assert.True(ModelLabelWith.Covers(field, "W2Person", new[] { "FirstName", "LastName" }));
        Assert.True(ModelLabelWith.Covers(field, "W2Person", new[] { "LastName" }));
        Assert.False(ModelLabelWith.Covers(field, "W2Person", new[] { "FirstName", "NationalCode" }));
        Assert.False(ModelLabelWith.Covers(field, "W2Other", new[] { "FirstName" }));
        Assert.False(ModelLabelWith.Covers(field, "W2Person", Array.Empty<string>()));
        Assert.False(ModelLabelWith.Covers(ModelRecords.Parse("wq", "task", Task(template.Replace(", \"labelWith\": \"model\"", "", StringComparison.Ordinal))).Field("assigned-to"), "W2Person", new[] { "FirstName" }));
    }
}
