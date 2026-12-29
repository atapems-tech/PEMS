using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2f, E0): a model adopts a table the definition names, with no CLR entity and no catalog row: the table, its key and its columns are plain identifiers of the definition,
/// a table-per-type table names its base table and the columns that table owns. Synthetic names only; the shipped models are checked for the form, not for a database.
/// </summary>
public sealed class ModelAdoptionTableTests
{
    private const string Minute = """
        { "adopt": { "entity": "Gathering", "table": { "name": "Gatherings", "key": "GatheringId" }, "columns": { "title": "Title", "held-on": "HeldOn" },
                     "system": { "is-active": "IsActive", "created-at": "CreatedDate" }, "write": false },
          "titleField": "title",
          "fields": [
            { "slug": "title", "type": "text", "maxLength": 200, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "held-on", "type": "datetime", "title": { "fa": "تاریخ", "en": "Held on" } } ] }
        """;

    private const string Split = """
        { "adopt": { "table": { "name": "Notes", "key": "PaperId", "base": { "name": "Papers", "key": "PaperId", "columns": ["Title", "IsActive", "CreatedDate"] } },
                     "write": true, "columns": { "title": "Title", "body": "Body" },
                     "system": { "is-active": "IsActive", "created-at": "CreatedDate", "created-by": null, "updated-at": null, "updated-by": null } },
          "titleField": "title",
          "fields": [
            { "slug": "title", "type": "text", "maxLength": 200, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "body", "type": "text", "maxLength": 200, "title": { "fa": "متن", "en": "Body" } } ] }
        """;

    private static IReadOnlyList<DefinitionFieldError> Check(string payload) => new ModelDefinitionKind().Validate(payload, new DefinitionLimits());

    private static Microsoft.EntityFrameworkCore.Metadata.IModel EmptyModel() => new ModelBuilder().FinalizeModel();

    [Fact]
    public void A_table_may_be_adopted_without_any_entity_in_the_catalog()
    {
        Assert.Empty(Check(Minute));
        var adopt = ModelRecords.Parse("desk", "minute", Minute).Adopt!;
        Assert.Equal(("Gathering", "Gatherings", "GatheringId"), (adopt.Entity, adopt.Store!.Name, adopt.Store.Key));
        Assert.Equal("dbo", adopt.Store.Schema);
    }

    [Fact]
    public void A_table_over_two_tables_is_adopted_with_its_base()
    {
        Assert.Empty(Check(Split));
        var adopt = ModelRecords.Parse("desk", "note", Split).Adopt!;
        Assert.Equal("Notes", adopt.Entity);   // no label: the table name audits
        Assert.Equal(["CreatedDate", "IsActive", "Title"], adopt.Store!.Base!.Columns.Order(StringComparer.Ordinal));
    }

    public static TheoryData<string, string, string> BadTables => new()
    {
        { Minute.Replace("\"Gatherings\"", "\"Gatherings; DROP\"", StringComparison.Ordinal), "/adopt/table", "wrong-type" },
        { Minute.Replace("\"GatheringId\"", "\"Id]\"", StringComparison.Ordinal), "/adopt/table", "wrong-type" },
        { Minute.Replace("\"Title\"", "\"Ti tle\"", StringComparison.Ordinal), "/adopt/columns/title", "unknown-property" },
        { Minute.Replace("\"entity\": \"Gathering\", ", "\"entity\": \"Gathering\", \"base\": \"Paper\", ", StringComparison.Ordinal), "/adopt/base", "unknown-property" },
        { Minute.Replace(", \"created-at\": \"CreatedDate\"", "", StringComparison.Ordinal), "/adopt/system/created-at", "required" },
        { Minute.Replace("\"table\": { \"name\": \"Gatherings\", \"key\": \"GatheringId\" }", "\"table\": { \"name\": \"Gatherings\" }", StringComparison.Ordinal), "/adopt/table", "wrong-type" },
    };

    [Theory]
    [MemberData(nameof(BadTables))]
    public void A_bad_table_adoption_is_refused(string payload, string pointer, string code)
        => Assert.Contains(Check(payload), e => e.Pointer == pointer && e.Code == code);

    private const string WithSideRow = """
        { "adopt": { "entity": "Gathering", "table": { "name": "Gatherings", "key": "GatheringId" },
                     "columns": { "title": "Title", "note": { "child": "Note", "key": "GatheringId", "column": "Body", "table": "GatheringNotes", "rowKey": "NoteId" } },
                     "system": { "is-active": "IsActive", "created-at": "CreatedDate" }, "write": false },
          "titleField": "title",
          "fields": [
            { "slug": "title", "type": "text", "maxLength": 200, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "note", "type": "text", "maxLength": 200, "title": { "fa": "یادداشت", "en": "Note" } } ] }
        """;

    [Fact]
    public void SCRUM_1250_rowKey_names_the_side_rows_own_key_column_and_needs_its_table()
    {
        var child = AdoptedChild.Parse(JsonNode.Parse(WithSideRow)!["adopt"]!["columns"]!["note"])!;
        Assert.Equal(("GatheringNotes", "NoteId"), (child.Table, child.RowKeyColumn));
        Assert.Null(AdoptedChild.Parse(JsonNode.Parse("""{ "child": "Note", "key": "GatheringId", "column": "Body", "table": "GatheringNotes" }"""))!.RowKeyColumn);

        Assert.DoesNotContain(Check(WithSideRow), e => e.Pointer.StartsWith("/adopt/columns/note", StringComparison.Ordinal));
        // a rowKey with no table, or one that is not a plain name, is refused
        Assert.Contains(Check(WithSideRow.Replace("\"table\": \"GatheringNotes\", ", "", StringComparison.Ordinal)), e => e.Pointer == "/adopt/columns/note/rowKey" && e.Code == "wrong-type");
        Assert.Contains(Check(WithSideRow.Replace("\"NoteId\"", "\"Note Id]\"", StringComparison.Ordinal)), e => e.Pointer == "/adopt/columns/note/rowKey" && e.Code == "wrong-type");
    }

    [Fact]
    public void Start_resolves_the_table_and_columns_from_the_definition_alone()
    {
        var type = ModelRecords.Parse("tabqa", "minute", Minute);
        Assert.Empty(ModelAdoptions.Register(type, EmptyModel()));
        var table = ModelAdoptions.TableOf(type.Key)!;
        Assert.Equal("[dbo].[Gatherings]", table.Table);
        Assert.Equal(("[Title]", "[GatheringId]", "[HeldOn]", "[IsActive]"), (RecordSql.Column(type, "title"), RecordSql.Column(type, "id"), RecordSql.Column(type, "held-on"), RecordSql.Column(type, "is-active")));
        Assert.Null(table.Parts);
    }

    private sealed class Models(string key, string payload) : IDefinitionStore
    {
        private readonly PublishedDefinition _model = new(SlugKinds.Model, key, "core", 1, payload, "hash");
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string wanted, string appKey = "core", CancellationToken ct = default) => Task.FromResult(kind == _model.Kind && wanted == _model.Key ? _model : null);
        public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<PublishedDefinition>>(kind == _model.Kind ? [_model] : []);
    }

    [Fact]
    public async Task SCRUM_1397_a_start_with_nothing_to_install_still_resolves_the_adopted_models()
    {
        var key = "tabqa.start-" + Guid.NewGuid().ToString("N")[..8];
        Assert.Null(ModelAdoptions.TableOf(key));
        await using var db = PemsDbContextFactory.CreateInMemory(key);
        var services = new ServiceCollection().AddSingleton(db).AddSingleton<IDefinitionStore>(new Models(key, Minute)).AddSingleton(new EntityCatalog()).BuildServiceProvider();
        Assert.Equal("1 adopted model(s), 0 problem(s)", await RecordSchemaApplier.StartAsync(services, NullLogger.Instance));
        Assert.Equal("[dbo].[Gatherings]", ModelAdoptions.TableOf(key)!.Table);
    }

    [Fact]
    public void A_table_over_two_tables_reads_the_view_and_writes_to_the_table_that_owns_each_column()
    {
        var type = ModelRecords.Parse("tabqa", "note", Split);
        Assert.Empty(ModelAdoptions.Register(type, EmptyModel()));
        var table = ModelAdoptions.TableOf(type.Key)!;
        Assert.Equal(("[dbo].[Notes]", "[dbo].[Papers]", "[PaperId]"), (table.Parts!.Child, table.Parts.Base, table.Parts.Key));
        Assert.Equal(new[] { "[CreatedDate]", "[IsActive]", "[Title]" }, table.BaseColumns.Order(StringComparer.Ordinal).ToArray());
        Assert.Contains("[Title]", table.BaseColumns);
        Assert.DoesNotContain("[Body]", table.BaseColumns);
        var missing = table.Missing(new HashSet<string> { "[dbo].[Notes].[PaperId]", "[dbo].[Papers].[CreatedDate]", "[dbo].[Papers].[IsActive]" });
        Assert.Contains("[Title]", missing);   // each column is looked for in the table that owns it
        Assert.Contains("[Body]", missing);
        Assert.DoesNotContain("[IsActive]", missing);
        var view = ModelAdoptions.ViewSql(table);
        Assert.Contains("FROM [dbo].[Notes] c INNER JOIN [dbo].[Papers] b ON b.[PaperId] = c.[PaperId]", view, StringComparison.Ordinal);
        Assert.Contains("b.[Title]", view, StringComparison.Ordinal);
        Assert.Contains("c.[Body]", view, StringComparison.Ordinal);
    }

    /// <summary>Every shipped model that adopts a task or register table names it in the definition; none names an entity of the catalog for it any more.</summary>
    [Theory]
    [InlineData("tasks.work-space", "WorkSpaces")]
    [InlineData("tasks.member", "WorkSpaceMembers")]
    [InlineData("tasks.status", "WorkItemStatuses")]
    [InlineData("tasks.transition", "WorkItemStatusTransitions")]
    [InlineData("tasks.type", "WorkItemTypes")]
    [InlineData("tasks.sprint", "Sprints")]
    [InlineData("tasks.comment", "WorkItemComments")]
    [InlineData("tasks.link", "WorkItemLinks")]
    [InlineData("tasks.watcher", "WorkItemWatchers")]
    [InlineData("tasks.item", "TaskItems")]
    [InlineData("tasks.meeting", "Meetings")]
    [InlineData("tasks.attendee", "MeetingAttendees")]
    [InlineData("vdr.item", "VDRItems")]
    [InlineData("vdr.submission", "VDRSubmissions")]
    [InlineData("vdr.comment", "DocumentComments")]
    [InlineData("vdr.hold-cycle", "DocumentHolds")]
    [InlineData("vdr.file", "DocumentAttachments")]
    [InlineData("documents.mdb", "ManufacturerDataBooks")]
    [InlineData("documents.mdb-document", "MDBDocuments")]
    [InlineData("documents.transmittal", "Transmittals")]
    [InlineData("documents.transmittal-item", "TransmittalItems")]
    [InlineData("documents.transmittal-recipient", "TransmittalRecipients")]
    public void The_shipped_models_adopt_their_table_by_name(string model, string table)
    {
        var adopt = ShippedDefinitions.Payload("model", model)["adopt"]!.AsObject();
        Assert.Equal(table, adopt["table"]!["name"]!.GetValue<string>());
        Assert.Null(adopt["base"]);
        var errors = Check(ShippedDefinitions.Payload("model", model).ToJsonString());
        Assert.DoesNotContain(errors, e => e.Pointer.StartsWith("/adopt", StringComparison.Ordinal));
    }

    [Fact]
    public void The_register_item_names_the_columns_its_base_table_owns()
    {
        var table = ShippedDefinitions.Payload("model", "vdr.item")["adopt"]!["table"]!.AsObject();
        Assert.Equal("Documents", table["base"]!["name"]!.GetValue<string>());
        Assert.Contains("DocumentNo", table["base"]!["columns"]!.AsArray().Select(c => c!.GetValue<string>()));
        Assert.DoesNotContain("DocumentNumber", table["base"]!["columns"]!.AsArray().Select(c => c!.GetValue<string>()));
    }

    [Fact]
    public void The_vdr_counters_are_made_on_first_use_not_registered_in_the_numbering_defaults()
    {
        var source = File.ReadAllText(Path.Combine(ShippedDefinitions.Folder, "..", "..", "Servises", "NumberingService.cs"));
        Assert.DoesNotContain("\"VdrDocument\"", source);
        Assert.DoesNotContain("\"VdrVendorDocument\"", source);
        Assert.Contains("{counter:VdrDocument:", File.ReadAllText(Path.Combine(ShippedDefinitions.Folder, "model", "core", "vdr.item.json")));   // the numbering form still names the counter; its row is made at the first number
    }
}
