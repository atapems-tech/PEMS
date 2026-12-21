using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1302 (E1-A9 part a of SCRUM-1250): a lookup of a model may point to a platform entity of the catalog (<c>"target": "entity:Project"</c>, labelled by <c>targetLabel</c>), as a record
/// type's lookup can (SCRUM-1006): the derived form offers it through <c>entity-options</c>, the derived list labels it through the catalog, and the start check reports an unknown entity or
/// label. Synthetic data only; the catalog here is a fake with one entity.
/// </summary>
public sealed class ModelEntityLookupTests
{
    private const string Minute = """
        { "titleField": "subject",
          "fields": [
            { "slug": "subject", "type": "text", "maxLength": 200, "title": { "fa": "موضوع", "en": "Subject" } },
            { "slug": "meeting", "type": "lookup", "target": "entity:Project", "targetLabel": "ProjectName", "required": true, "title": { "fa": "جلسه", "en": "Meeting" } } ] }
        """;

    private static IReadOnlyList<DefinitionFieldError> Check(string payload) => new ModelDefinitionKind().Validate(payload, new DefinitionLimits());

    private static EntityCatalog Catalog() => new EntityCatalog().Add<Project>("ProjectId", b => b.Read("Desk.Meeting.Read").Readable("ProjectName", "IsActive"));

    private static PublishedDefinition Model(string payload = Minute) => new(SlugKinds.Model, "desk.minute", "core", 1, payload, "h-minute", """{ "fa": "صورت‌جلسه", "en": "Minute" }""");

    private sealed class Store(params PublishedDefinition[] definitions) : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult(definitions.FirstOrDefault(d => d.Kind == kind && d.Key == key));
        public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<PublishedDefinition>>(definitions.Where(d => d.Kind == kind).ToList());
    }

    private sealed class DenyAll : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(false);
    }

    [Fact]
    public void A_model_lookup_may_point_to_a_platform_entity()
    {
        Assert.Empty(Check(Minute));
        Assert.Empty(new ModelDefinitionKind().References(Minute));
        var meeting = ModelRecords.Parse("desk", "minute", Minute).Field("meeting")!;
        Assert.Equal(("entity:Project", "ProjectName"), (meeting.Target, meeting.TargetLabel));
    }

    public static TheoryData<string, string, string> BadEntityLookups => new()
    {
        { Minute.Replace("entity:Project", "entity:meeting", StringComparison.Ordinal), "/fields/1/target", "required" },
        { Minute.Replace(", \"targetLabel\": \"ProjectName\"", "", StringComparison.Ordinal), "/fields/1/targetLabel", "required" },
        { Minute.Replace("\"target\": \"entity:Project\"", "\"target\": \"desk.meeting\"", StringComparison.Ordinal), "/fields/1/targetLabel", "wrong-type" },
        { Minute.Replace("\"targetLabel\": \"ProjectName\"", "\"targetLabel\": \"Project Name\"", StringComparison.Ordinal), "/fields/1/targetLabel", "wrong-type" },
    };

    [Theory]
    [MemberData(nameof(BadEntityLookups))]
    public void A_bad_entity_lookup_is_refused(string payload, string pointer, string code)
        => Assert.Contains(Check(payload), e => e.Pointer == pointer && e.Code == code);

    [Fact]
    public async Task The_derived_form_offers_the_entity_through_entity_options()
    {
        var info = ModelInfo.From(Model())!;
        var field = ModelDefaults.Form(info)["fields"]!.AsArray().Select(f => f!.AsObject()).Single(f => (string?)f["name"] == "meeting");
        Assert.Equal("desk.minute.meeting.options", (string?)field["optionsFrom"]);
        var source = JsonNode.Parse((await new DerivedModelStore(new Store(Model()), catalog: Catalog()).GetPublishedAsync("data-source", "desk.minute.meeting.options"))!.PayloadJson)!;
        Assert.Equal("entity-options", (string?)source["provider"]);
        Assert.Equal(("Project", "ProjectId", "ProjectName", "IsActive"),
            ((string?)source["parameters"]!["entity"], (string?)source["parameters"]!["value"], (string?)source["parameters"]!["label"], (string?)source["parameters"]!["active"]));
        // only a lookup to an entity has such a source
        Assert.Null(await new DerivedModelStore(new Store(Model()), catalog: Catalog()).GetPublishedAsync("data-source", "desk.minute.subject.options"));
    }

    [Fact]
    public void The_derived_list_labels_the_lookup_with_the_entitys_title()
    {
        var grid = ModelDefaults.Grid(ModelInfo.From(Model())!);
        var lookup = grid["parameters"]!["lookups"]!.AsArray().Select(l => l!.AsObject()).Single(l => (string?)l["field"] == "meeting");
        Assert.Equal(("meeting_label", "ProjectName"), ((string?)lookup["name"], (string?)lookup["label"]));
    }

    [Fact]
    public void An_unknown_entity_is_a_start_problem()
    {
        Assert.Empty(RecordEntityLookups.Problems(ModelRecords.Parse("desk", "minute", Minute), Catalog()));
        var unknown = ModelRecords.Parse("desk", "minute", Minute.Replace("entity:Project", "entity:Gathering", StringComparison.Ordinal));
        Assert.Contains("'Gathering' is not an entity of the catalog", Assert.Single(RecordEntityLookups.Problems(unknown, Catalog())), StringComparison.Ordinal);
        var badLabel = ModelRecords.Parse("desk", "minute", Minute.Replace("\"ProjectName\"", "\"Location\"", StringComparison.Ordinal));
        Assert.Contains("'Location' is not a readable property of Project", Assert.Single(RecordEntityLookups.Problems(badLabel, Catalog())), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_reader_without_the_entitys_read_right_gets_an_empty_label()
    {
        await using var services = new ServiceCollection().AddSingleton(Catalog()).AddSingleton<IDefinitionAccess>(new DenyAll()).BuildServiceProvider();
        Assert.Null(await RecordEntityLookups.LabelsAsync(services, "Project", "ProjectName", [1, 2], ["Desk.Reader"], CancellationToken.None));
    }

    [Fact]
    public void A_record_type_entity_lookup_reads_as_before()
    {
        const string payload = """{ "fields": [ { "name": "departmentId", "type": "lookup", "target": "entity:Department", "title": { "fa": "واحد", "en": "Department" } } ] }""";
        Assert.Empty(new RecordTypeKind().Validate(payload, new DefinitionLimits()));
        Assert.Null(RecordTypeKind.Parse("desk-request", payload).Field("departmentId")!.TargetLabel);
        Assert.Empty(new RecordTypeKind().References(payload));
    }
}
