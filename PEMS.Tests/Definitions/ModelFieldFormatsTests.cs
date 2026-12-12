using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1302 (A13 of SCRUM-1250, the stream A hooks of E2 §2): the field formats of stream E's components on a model. Rich text (<c>format: html</c>, <c>images</c>) is offered in the editor
/// and cleaned on write, a file field carries its profile and limit, a decimal may be a rank (placed last in its scope on write), a screen's <c>view</c> derives a custom page and expands a
/// list or detail, and an update may carry the row version it read. Synthetic data only.
/// </summary>
public sealed class ModelFieldFormatsTests
{
    private const string Ticket = """
        { "titleField": "subject",
          "fields": [
            { "slug": "subject", "type": "text", "maxLength": 200, "title": { "fa": "موضوع", "en": "Subject" } },
            { "slug": "body", "type": "text", "multiline": true, "format": "html", "images": true, "title": { "fa": "متن", "en": "Body" } },
            { "slug": "note", "type": "text", "multiline": true, "format": "html", "title": { "fa": "یادداشت", "en": "Note" } },
            { "slug": "evidence", "type": "file", "profile": "pdf", "maxFileMb": 20, "title": { "fa": "مستند", "en": "Evidence" } },
            { "slug": "space", "type": "number", "title": { "fa": "فضا", "en": "Space" } },
            { "slug": "rank", "type": "decimal", "scale": 3, "rank": { "scope": ["space"], "active": "is-active" }, "title": { "fa": "رتبه", "en": "Rank" } } ] }
        """;

    private static IReadOnlyList<DefinitionFieldError> Check(string payload) => new ModelDefinitionKind().Validate(payload, new DefinitionLimits());

    private static PublishedDefinition Model() => new(SlugKinds.Model, "desk.ticket", "core", 1, Ticket, "h-ticket", """{ "fa": "تیکت", "en": "Ticket" }""");

    private static PublishedDefinition Screen(string slug, string payload) => new(SlugKinds.Screen, "desk.ticket." + slug, "core", 1, payload, "s-" + slug, """{ "fa": "تابلو", "en": "Board" }""");

    private sealed class Store(params PublishedDefinition[] definitions) : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult(definitions.FirstOrDefault(d => d.Kind == kind && d.Key == key));
        public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<PublishedDefinition>>(definitions.Where(d => d.Kind == kind).ToList());
    }

    [Fact]
    public void The_formats_are_read_into_the_record_type()
    {
        Assert.Empty(Check(Ticket));
        var type = ModelRecords.Parse("desk", "ticket", Ticket);
        Assert.Equal(("html", true), (type.Field("body")!.Format, type.Field("body")!.Images));
        Assert.Equal(("html", false), (type.Field("note")!.Format, type.Field("note")!.Images));
        Assert.Equal(("pdf", 20), (type.Field("evidence")!.Profile, type.Field("evidence")!.MaxFileMb));
        Assert.Equal(["space"], type.Field("rank")!.Rank!.Scope);
        Assert.Null(type.Field("subject")!.Format);
    }

    public static TheoryData<string, string, string> BadFormats => new()
    {
        { Ticket.Replace("\"maxLength\": 200,", "\"maxLength\": 200, \"format\": \"markdown\",", StringComparison.Ordinal), "/fields/0/format", "wrong-type" },
        { Ticket.Replace("\"type\": \"number\",", "\"type\": \"number\", \"format\": \"html\",", StringComparison.Ordinal), "/fields/4/format", "wrong-type" },
        { Ticket.Replace("\"maxLength\": 200,", "\"maxLength\": 200, \"images\": true,", StringComparison.Ordinal), "/fields/0/images", "wrong-type" },
        { Ticket.Replace("\"maxLength\": 200,", "\"maxLength\": 200, \"profile\": \"pdf\",", StringComparison.Ordinal), "/fields/0/profile", "not-applicable" },
        { Ticket.Replace("\"maxFileMb\": 20", "\"maxFileMb\": 900", StringComparison.Ordinal), "/fields/3/maxFileMb", "range" },
        { Ticket.Replace("\"type\": \"number\",", "\"type\": \"number\", \"rank\": { \"scope\": [] },", StringComparison.Ordinal), "/fields/4/rank", "wrong-type" },
        { Ticket.Replace("\"scope\": [\"space\"]", "\"scope\": [\"galaxy\"]", StringComparison.Ordinal), "/fields/5/rank/scope/0", "unknown-field" },
    };

    [Theory]
    [MemberData(nameof(BadFormats))]
    public void A_bad_format_is_refused_at_its_pointer(string payload, string pointer, string code)
        => Assert.Contains(Check(payload), e => e.Pointer == pointer && e.Code == code);

    [Fact]
    public void The_derived_form_offers_the_editor_with_an_upload_url_only_when_images_is_true()
    {
        var fields = ModelDefaults.Form(ModelInfo.From(Model())!)["fields"]!.AsArray().Select(f => f!.AsObject()).ToDictionary(f => (string)f["name"]!);
        Assert.Equal(("richText", "/a/desk.ticket.image"), ((string?)fields["body"]["kind"], (string?)fields["body"]["uploadUrl"]));
        Assert.Equal("richText", (string?)fields["note"]["kind"]);
        Assert.Null(fields["note"]["uploadUrl"]);
    }

    [Fact]
    public async Task The_image_action_is_derived_only_for_a_model_whose_editor_takes_pictures()
    {
        var image = JsonNode.Parse((await new DerivedModelStore(new Store(Model())).GetPublishedAsync("action", "desk.ticket.image"))!.PayloadJson)!;
        Assert.Equal((EditorImageAction.HandlerKey, "desk.ticket.write"), ((string?)image["handler"], (string?)image["permission"]));
        var noPictures = new PublishedDefinition(SlugKinds.Model, "desk.ticket", "core", 1, Ticket.Replace("\"images\": true, ", "", StringComparison.Ordinal), "h-ticket", """{ "fa": "تیکت", "en": "Ticket" }""");
        Assert.Null(await new DerivedModelStore(new Store(noPictures)).GetPublishedAsync("action", "desk.ticket.image"));
    }

    [Fact]
    public void The_list_shows_no_rich_text_column()   // the grid never shows raw HTML: a multiline field is not a column
    {
        var columns = JsonNode.Parse(ModelDefaults.ListPage(ModelInfo.From(Model())!).ToJsonString())!.ToJsonString();
        Assert.DoesNotContain("\"key\":\"body\"", columns, StringComparison.Ordinal);
        Assert.DoesNotContain("\"key\":\"note\"", columns, StringComparison.Ordinal);
    }

    [Fact]
    public void The_html_and_rank_steps_run_only_for_a_type_that_has_them()
    {
        var type = ModelRecords.Parse("desk", "ticket", Ticket);
        Assert.Equal(["defaults", "initial-status", "html", "compute", "required", "gate", "rules", "unique", "rank", "insert", "rollups"], RecordWrites.CreateSteps(type, hasFlow: false));
        Assert.Equal(["status-guard", "html", "required-changed-only", "compute", "rules", "unique", "rank", "update", "rollups"], RecordWrites.UpdateSteps(type));
        var plain = ModelRecords.Parse("desk", "plain", """{ "fields": [ { "slug": "subject", "type": "text", "title": { "fa": "موضوع", "en": "Subject" } } ] }""");
        Assert.DoesNotContain("html", RecordWrites.CreateSteps(plain, hasFlow: false));
        Assert.DoesNotContain("rank", RecordWrites.UpdateSteps(plain));
    }

    [Fact]
    public void A_posted_row_version_is_hex_text()
    {
        Assert.Equal(new byte[] { 0, 0, 0, 0, 0, 0, 0x0A, 0x0B }, RecordWrites.Version("0000000000000A0B"));
        Assert.Null(RecordWrites.Version("zz"));
        Assert.Null(RecordWrites.Version("ABC"));
    }

    [Fact]
    public async Task A_custom_screen_with_a_view_derives_a_page_with_that_view()
    {
        var store = new DerivedModelStore(new Store(Model(), Screen("board", """{ "purpose": "custom", "view": { "kind": "cards", "title": "subject" } }""")));
        var page = (await store.GetPublishedAsync("page", "desk.ticket.board"))!.PayloadJson;
        Assert.Contains("/d/desk.ticket.board", page, StringComparison.Ordinal);
        Assert.Contains("desk-ticket-board-view", page, StringComparison.Ordinal);
        var source = JsonNode.Parse((await store.GetPublishedAsync("data-source", "desk.ticket.board"))!.PayloadJson)!;
        Assert.Equal(ScreenViews.Provider, (string?)source["provider"]);
    }

    [Fact]
    public async Task A_custom_screen_without_a_view_still_derives_nothing()
    {
        var store = new DerivedModelStore(new Store(Model(), Screen("board", """{ "purpose": "custom" }""")));
        Assert.Null(await store.GetPublishedAsync("page", "desk.ticket.board"));
        Assert.Null(await store.GetPublishedAsync("data-source", "desk.ticket.board"));
    }

    [Fact]
    public async Task A_list_screen_with_a_view_shows_the_view_in_place_of_the_grid()
    {
        var store = new DerivedModelStore(new Store(Model(), Screen("list", """{ "purpose": "list", "view": { "kind": "cards", "title": "subject" } }""")));
        var page = (await store.GetPublishedAsync("page", "desk.ticket"))!.PayloadJson;
        Assert.Contains("desk-ticket-list-view", page, StringComparison.Ordinal);
        Assert.DoesNotContain("entity-list", page, StringComparison.Ordinal);
    }
}
