using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// A lookup names the model it points to and, with <c>targetLabel</c>, the field that labels it: the derived form offers its rows, the derived list shows the label, and the start check reports a
/// name the model has not. Synthetic data, and the shipped models.
/// </summary>
public sealed class ModelLookupLabelTests
{
    private const string Minute = """
        { "titleField": "subject",
          "fields": [
            { "slug": "subject", "type": "text", "maxLength": 200, "title": { "fa": "موضوع", "en": "Subject" } },
            { "slug": "meeting", "type": "lookup", "target": "desk.meeting", "targetLabel": "name", "required": true, "title": { "fa": "جلسه", "en": "Meeting" } } ] }
        """;

    private const string Meeting = """
        { "titleField": "name", "fields": [ { "slug": "name", "type": "text", "maxLength": 100, "title": { "fa": "نام", "en": "Name" } } ] }
        """;

    private static string With(string from, string to) => Minute.Replace(from, to, StringComparison.Ordinal);

    private static IReadOnlyList<DefinitionFieldError> Check(string payload) => new ModelDefinitionKind().Validate(payload, new DefinitionLimits());

    private static PublishedDefinition Model(string payload = Minute) => new(SlugKinds.Model, "desk.minute", "core", 1, payload, "h-minute", """{ "fa": "صورت‌جلسه", "en": "Minute" }""");

    private static StubDefinitionStore Store(string minute = Minute)
        => new(Model(minute), new PublishedDefinition(SlugKinds.Model, "desk.meeting", "core", 1, Meeting, "h-meeting", """{ "fa": "جلسه", "en": "Meeting" }"""));

    private sealed class Nobody : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(false);
    }

    [Fact]
    public void A_lookup_names_a_model_and_a_field_of_it()
    {
        Assert.Empty(Check(Minute));
        Assert.Empty(Check(With(", \"targetLabel\": \"name\"", "")));   // the title of the model labels it
        Assert.Contains(new ModelDefinitionKind().References(Minute), r => r is { ToKind: "model", ToKey: "desk.meeting" });
        var meeting = ModelRecords.Parse("desk", "minute", Minute).Field("meeting")!;
        Assert.Equal(("desk.meeting", "name"), (meeting.Target, meeting.TargetLabel));
    }

    public static TheoryData<string, string, string> Wrong => new()
    {
        { With("\"desk.meeting\"", "\"entity:Meeting\""), "/fields/1/target", "required" },
        { With("\"desk.meeting\"", "\"Meeting\""), "/fields/1/target", "required" },
        { With("\"targetLabel\": \"name\"", "\"targetLabel\": \"Meeting name\""), "/fields/1/targetLabel", "wrong-type" },
        { With("\"maxLength\": 200,", "\"maxLength\": 200, \"targetLabel\": \"name\","), "/fields/0/targetLabel", "wrong-type" },
    };

    [Theory]
    [MemberData(nameof(Wrong))]
    public void A_wrong_lookup_is_refused(string payload, string pointer, string code)
        => Assert.Contains(Check(payload), e => e.Pointer == pointer && e.Code == code);

    [Theory]
    [InlineData(Minute, "desk.minute.meeting.options")]
    [InlineData("", "desk.meeting.options")]   // without a label of its own the lookup takes the choices of the model
    public void The_derived_form_offers_the_rows_of_the_model(string payload, string source)
    {
        var info = ModelInfo.From(Model(payload.Length > 0 ? payload : With(", \"targetLabel\": \"name\"", "")))!;
        var field = ModelDefaults.Form(info)["fields"]!.AsArray().Select(f => f!.AsObject()).Single(f => (string?)f["name"] == "meeting");
        Assert.Equal(source, (string?)field["optionsFrom"]);
    }

    [Fact]
    public async Task The_choices_of_a_labelled_lookup_are_read_from_its_model()
    {
        var store = new DerivedModelStore(Store());
        var source = JsonNode.Parse((await store.GetPublishedAsync("data-source", "desk.minute.meeting.options"))!.PayloadJson)!;
        Assert.Equal(("record-options", "desk.meeting", "name"), ((string?)source["provider"], (string?)source["parameters"]!["recordType"], (string?)source["parameters"]!["label"]));
        Assert.Null(await store.GetPublishedAsync("data-source", "desk.minute.subject.options"));   // no lookup
    }

    [Fact]
    public void The_derived_list_shows_the_label()
    {
        var lookup = ModelDefaults.Grid(ModelInfo.From(Model())!)["parameters"]!["lookups"]!.AsArray().Single(l => (string?)l!["field"] == "meeting")!;
        Assert.Equal(("meeting_label", "name"), ((string?)lookup["name"], (string?)lookup["label"]));
    }

    [Fact]
    public void The_start_check_names_what_the_model_has_not()
    {
        static IReadOnlyList<string> Problems(string minute)
        {
            var types = new[] { ModelRecords.Parse("desk", "minute", minute), ModelRecords.Parse("desk", "meeting", Meeting) }.ToDictionary(t => t.Key);
            return LookupTargets.Problems(types["desk.minute"], types).ToList();
        }
        Assert.Empty(Problems(Minute));
        Assert.Contains("'desk.gathering' is not a field of desk.gathering", Assert.Single(Problems(With("desk.meeting", "desk.gathering"))), StringComparison.Ordinal);
        Assert.Contains("'place' is not a field of desk.meeting", Assert.Single(Problems(With("\"targetLabel\": \"name\"", "\"targetLabel\": \"place\""))), StringComparison.Ordinal);
        const string rule = "\"targetLabel\": \"name\", \"mustExist\": { \"where\": { \"place\": \"x\", \"is-active\": true }, \"message\": { \"fa\": \"یافت نشد\", \"en\": \"Not found\" } }";
        Assert.Contains("'place' is not a field of desk.meeting", Assert.Single(Problems(With("\"targetLabel\": \"name\"", rule))), StringComparison.Ordinal);
    }

    [Fact]
    public void Every_shipped_lookup_names_fields_of_its_model()
    {
        var types = ShippedDefinitions.All("model").Select(d => ModelRecords.Parse(d.Key.Split('.')[0], d.Key.Split('.')[1], d.Payload)).ToDictionary(t => t.Key);
        Assert.Empty(types.Values.SelectMany(t => LookupTargets.Problems(t, types)));
        var group = types["correspondence.contact-group"];   // its link lists name models too
        Assert.Equal(2, LookupTargets.Problems(group, new Dictionary<string, RecordType>()).Count(p => p.Contains("the link list", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]   // labelWith model: the right of the model that shows the label is enough
    public async Task A_reader_without_the_right_of_the_model_sees_no_label(bool byModel)
    {
        var minute = byModel ? With("\"targetLabel\": \"name\"", "\"targetLabel\": \"name\", \"labelWith\": \"model\"") : Minute;
        await using var services = new ServiceCollection().AddSingleton<IDefinitionAccess, Nobody>().AddSingleton<IDefinitionStore>(Store(minute)).AddSingleton<RecordTypeRegistry>().BuildServiceProvider();
        var lookups = new JsonArray(new JsonObject { ["name"] = "meetingName", ["field"] = "meeting", ["label"] = "{name}" });
        var sql = await RecordLabelTemplates.SqlAsync(services, ModelRecords.Parse("desk", "minute", minute), lookups, "meetingName", ["subject", "meeting"], ["Desk.Reader"], "en", default);
        Assert.Equal(byModel, sql is not null);
    }
}
