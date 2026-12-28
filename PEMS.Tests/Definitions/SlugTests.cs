using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1252 (design §3.4d): the slug format, the slug made from the English name, the reserved words, the first free slug among siblings, the keys of the four kinds, and the check by address.</summary>
public sealed class SlugTests
{
    [Theory]
    [InlineData("survey", true)]
    [InlineData("work-orders", true)]
    [InlineData("a1-b2", true)]
    [InlineData("x", true)]
    [InlineData("", false)]
    [InlineData("1st", false)]
    [InlineData("-a", false)]
    [InlineData("a-", false)]
    [InlineData("a--b", false)]
    [InlineData("a_b", false)]
    [InlineData("Ab", false)]
    [InlineData("a b", false)]
    [InlineData("a.b", false)]
    public void The_format_is_lowercase_letters_digits_and_single_dashes(string slug, bool valid) => Assert.Equal(valid, Slug.IsValid(slug));

    [Fact]
    public void A_slug_has_at_most_60_characters()
    {
        Assert.True(Slug.IsValid(new string('a', 60)));
        Assert.False(Slug.IsValid(new string('a', 61)));
    }

    [Theory]
    [InlineData("Work Orders", "work-orders")]
    [InlineData("  Due   date ", "due-date")]
    [InlineData("Is_Active?", "is-active")]
    [InlineData("C++ / C#", "c-c")]
    [InlineData("2024 Budget", "x2024-budget")]
    [InlineData("--Hello--World--", "hello-world")]
    [InlineData("فرم ارزیابی", "")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void The_slug_is_made_from_the_English_name(string? name, string expected) => Assert.Equal(expected, Slug.FromName(name));

    private static JsonObject SharedCases() => (JsonObject)JsonNode.Parse(File.ReadAllText(Path.Combine(SupportedReleases.RepoRoot(), "tools", "js-tests", "slug-cases.json")))!;

    /// <summary>SCRUM-1253: the server gives the answers the page gives (PemsSlug.make): one file of cases for the two.</summary>
    [Fact]
    public void The_server_gives_the_answers_of_the_shared_cases()
    {
        var cases = SharedCases()["cases"]!.AsArray();
        Assert.Contains(cases, c => ((string)c!["name"]!).Contains('\u212A'));   // the Kelvin sign: its lowercase is k, but it is no ASCII letter
        Assert.Contains(cases, c => ((string)c!["name"]!).Contains('\u0130'));   // the Turkish dotted capital I
        foreach (var c in cases)
        {
            var name = (string)c!["name"]!;
            Assert.Equal((string)c["slug"]!, Slug.FromName(name));
        }
        foreach (var v in SharedCases()["valid"]!.AsArray()) Assert.True(Slug.IsValid((string)v!), (string)v!);
        foreach (var v in SharedCases()["invalid"]!.AsArray()) Assert.False(Slug.IsValid((string)v!), (string)v!);
    }

    [Fact]
    public void A_long_name_is_cut_to_60_with_no_dash_at_the_end()
    {
        var slug = Slug.FromName(new string('a', 59) + " bcd");
        Assert.Equal(new string('a', 59), slug);
        Assert.True(Slug.IsValid(Slug.FromName(string.Join(' ', Enumerable.Repeat("word", 40)))));
    }

    [Fact]
    public void The_reserved_words_are_refused_per_kind()
    {
        foreach (var m in new[] { "admin", "dbo", "sys", "guest", "information-schema", "api", "account", "preview", "p", "f", "d", "a" }) Assert.True(Slug.IsReserved(SlugKinds.Module, m), m);
        foreach (var x in new[] { "new", "edit" }) Assert.True(Slug.IsReserved(SlugKinds.Model, x), x);
        foreach (var f in new[] { "id", "record-key", "is-active", "created-at", "created-by", "updated-at", "updated-by", "row-version" }) Assert.True(Slug.IsReserved(SlugKinds.Field, f), f);
        Assert.False(Slug.IsReserved(SlugKinds.Field, "admin"));      // a field may be called admin
        Assert.False(Slug.IsReserved(SlugKinds.Module, "id"));        // a module may be called id
        Assert.Equal(SlugProblem.Reserved, Slug.Check(SlugKinds.Field, "created-at", []).Problem);
        Assert.Equal("created-at-2", Slug.Check(SlugKinds.Field, "created-at", []).Suggestion);
    }

    [Fact]
    public void A_taken_slug_gets_the_next_free_number()
    {
        Assert.Equal("due-date", Slug.Free(SlugKinds.Field, "due-date", []));
        Assert.Equal("due-date-2", Slug.Free(SlugKinds.Field, "due-date", ["due-date"]));
        Assert.Equal("due-date-4", Slug.Free(SlugKinds.Field, "due-date", ["due-date", "due-date-2", "due-date-3"]));
        var check = Slug.Check(SlugKinds.Field, "due-date", ["due-date"]);
        Assert.False(check.Available);
        Assert.Equal(SlugProblem.Taken, check.Problem);
        Assert.Equal("taken", check.ProblemCode);
        Assert.Equal("due-date-2", check.Suggestion);
    }

    [Fact]
    public void The_numbered_slug_stays_within_60_characters()
    {
        var full = new string('a', 60);
        var free = Slug.Free(SlugKinds.Model, full, [full]);
        Assert.Equal(new string('a', 58) + "-2", free);
        Assert.True(Slug.IsValid(free));
    }

    [Fact]
    public void A_free_slug_is_available_and_messages_are_in_both_languages()
    {
        var ok = Slug.Check(SlugKinds.Model, "question", ["answer"]);
        Assert.True(ok.Available);
        Assert.Null(ok.ProblemCode);
        Assert.Equal("question", ok.Suggestion);
        foreach (var problem in Enum.GetValues<SlugProblem>().Where(p => p != SlugProblem.None))
        {
            var (fa, en) = new SlugCheck("x", false, null, problem).Message;
            Assert.False(string.IsNullOrWhiteSpace(fa));
            Assert.False(string.IsNullOrWhiteSpace(en));
        }
    }

    [Fact]
    public void A_slug_of_the_wrong_format_suggests_the_cleaned_slug()
    {
        var check = Slug.Check(SlugKinds.Field, "Due_Date", []);
        Assert.Equal(SlugProblem.Format, check.Problem);
        Assert.Equal("due-date", check.Suggestion);
        Assert.Equal(SlugProblem.Empty, Slug.Check(SlugKinds.Field, " ", []).Problem);
    }

    [Theory]
    [InlineData("module", "survey", null, "survey", "survey")]
    [InlineData("model", "survey", null, "question", "survey.question")]
    [InlineData("screen", "survey", "question", "board", "survey.question.board")]
    [InlineData("screen", "survey", null, "dashboard", "survey.dashboard")]
    [InlineData("workflow", "survey", "question", "question", "survey.question")]
    [InlineData("flow", "survey", "question", "question", "survey.question")]
    public void The_key_of_the_four_kinds_is_the_address_of_slugs(string kind, string module, string? model, string slug, string key)
    {
        Assert.Equal(key, Slug.KeyOf(kind, module, model, slug));
        Assert.True(Slug.TryParseKey(kind, key, out var m, out var x, out var s));
        Assert.Equal(module, m);
        Assert.Equal(model, x);
        Assert.Equal(slug, s);
    }

    [Theory]
    [InlineData("workflow", "erm-approval")]
    [InlineData("flow", "erm-approval")]
    [InlineData("model", "survey")]
    [InlineData("model", "Survey.Question")]
    [InlineData("module", "a.b")]
    public void A_wrong_key_is_not_a_slug_address(string kind, string key) => Assert.False(Slug.TryParseKey(kind, key, out _, out _, out _));

    private sealed class Store(params PublishedDefinition[] items) : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult(items.FirstOrDefault(d => d.Kind == kind && d.Key == key));
        public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<PublishedDefinition>>(items.Where(d => d.Kind == kind).ToList());
    }

    private static PublishedDefinition Def(string kind, string key, string payload = "{}") => new(kind, key, "core", 1, payload, "h");

    private static readonly Store Sample = new(
        Def("module", "survey"), Def("module", "erm"),
        Def("model", "survey.question", """{ "fields": [ { "slug": "title" }, { "slug": "kind", "choices": [ { "slug": "single" }, { "slug": "multiple" } ] } ] }"""),
        Def("model", "survey.answer"), Def("model", "erm.risk"),
        Def("screen", "survey.dashboard"), Def("screen", "survey.question.board"),
        Def("workflow", "survey.question", """{ "statuses": [ { "slug": "draft" }, { "slug": "open" } ], "transitions": [ { "slug": "open" } ] }"""),
        Def("workflow", "erm-approval"));

    private static Task<SlugCheck> Check(string kind, string? module, string? model, string? slug, string? parent = null, string? name = null, string? self = null, string[]? taken = null)
        => new SlugAvailability(Sample).CheckAsync(new SlugQuery(kind, module, model, parent, slug, name, self, taken));

    [Fact]
    public async Task Siblings_are_found_in_their_own_scope_only()
    {
        Assert.Equal(SlugProblem.Taken, (await Check("module", null, null, "survey")).Problem);
        Assert.True((await Check("module", null, null, "work-orders")).Available);
        Assert.Equal(SlugProblem.Taken, (await Check("model", "survey", null, "answer")).Problem);
        Assert.True((await Check("model", "survey", null, "risk")).Available);                      // risk is a model of another module
        Assert.Equal(SlugProblem.Taken, (await Check("model", "survey", null, "dashboard")).Problem);  // a module screen lives at /survey/dashboard
        Assert.Equal(SlugProblem.Taken, (await Check("screen", "survey", null, "answer")).Problem);   // and a module screen may not take a model's address
        Assert.True((await Check("screen", "survey", "question", "answer")).Available);              // a screen of a model only meets the screens of that model
        Assert.Equal(SlugProblem.Taken, (await Check("screen", "survey", "question", "board")).Problem);
        Assert.Equal(SlugProblem.Taken, (await Check("field", "survey", "question", "title")).Problem);
        Assert.True((await Check("field", "survey", "answer", "title")).Available);                   // fields of another model
        Assert.True((await Check("field", "survey", "question", "board")).Available);                 // a field may share a slug with a screen
        Assert.Equal(SlugProblem.Taken, (await Check("status", "survey", "question", "open")).Problem);
        Assert.Equal(SlugProblem.Taken, (await Check("transition", "survey", "question", "open")).Problem);
        Assert.True((await Check("transition", "survey", "question", "draft")).Available);
        Assert.Equal(SlugProblem.Taken, (await Check("choice", "survey", "question", "single", parent: "kind")).Problem);
        Assert.True((await Check("choice", "survey", "question", "single", parent: "title")).Available);
    }

    [Fact]
    public async Task One_workflow_per_model()
    {
        var check = await Check("workflow", "survey", "question", "question-flow");
        Assert.Equal(SlugProblem.OnePerModel, check.Problem);
        Assert.Null(check.Suggestion);
        Assert.True((await Check("workflow", "survey", "answer", "answer-flow")).Available);
        Assert.True((await Check("workflow", "survey", "question", "question-flow", self: "question-flow")).Available);   // the workflow itself, edited
    }

    [Fact]
    public async Task The_name_self_and_form_siblings_are_used()
    {
        var made = await Check("field", "survey", "question", null, name: "Title");
        Assert.Equal("title", made.Slug);
        Assert.Equal("title-2", made.Suggestion);
        Assert.True((await Check("field", "survey", "question", "title", self: "title")).Available);
        Assert.Equal("due-2", (await Check("field", "survey", "question", "due", taken: ["due"])).Suggestion);
        Assert.Equal(SlugProblem.NoParent, (await Check("field", "survey", null, "due")).Problem);
        Assert.Equal(SlugProblem.NoParent, (await Check("choice", "survey", "question", "x")).Problem);
        Assert.Equal(SlugProblem.NoParent, (await Check("table", "survey", null, "x")).Problem);
    }

    /// <summary>SCRUM-1265: definitions that exist only as drafts, and the open drafts of a model and a workflow.</summary>
    private sealed class Drafts(Dictionary<string, string[]> keys, Dictionary<string, string> payloads) : ISlugDrafts
    {
        public Task<IReadOnlyList<string>> KeysAsync(string kind, string appKey, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<string>>(keys.TryGetValue(kind, out var k) ? k : []);

        public Task<string?> DraftPayloadAsync(string kind, string key, string appKey, CancellationToken ct = default)
            => Task.FromResult(payloads.TryGetValue(kind + ":" + key, out var p) ? p : null);
    }

    [Fact]
    public async Task Siblings_that_exist_only_as_drafts_are_taken_too()
    {
        var drafts = new Drafts(
            new() { ["module"] = ["work-orders"], ["model"] = ["survey.poll"], ["screen"] = ["survey.overview"], ["workflow"] = ["survey.answer"] },
            new()
            {
                ["model:survey.question"] = """{ "fields": [ { "slug": "title" }, { "slug": "due-date" }, { "slug": "kind", "choices": [ { "slug": "ranked" } ] } ] }""",
                ["workflow:survey.question"] = """{ "statuses": [ { "slug": "closed" } ], "transitions": [ { "slug": "close" } ] }""",
            });
        Task<SlugCheck> With(string kind, string? module, string? model, string slug, string? parent = null)
            => new SlugAvailability(Sample, drafts).CheckAsync(new SlugQuery(kind, module, model, parent, slug));

        Assert.Equal(SlugProblem.Taken, (await With("module", null, null, "work-orders")).Problem);
        Assert.Equal(SlugProblem.Taken, (await With("model", "survey", null, "poll")).Problem);
        Assert.Equal(SlugProblem.Taken, (await With("model", "survey", null, "overview")).Problem);     // a draft module screen
        Assert.Equal(SlugProblem.Taken, (await With("screen", "survey", null, "poll")).Problem);        // a draft model
        Assert.Equal(SlugProblem.Taken, (await With("field", "survey", "question", "due-date")).Problem);
        Assert.Equal(SlugProblem.Taken, (await With("field", "survey", "question", "title")).Problem);  // published and in the draft
        Assert.Equal(SlugProblem.Taken, (await With("choice", "survey", "question", "ranked", "kind")).Problem);
        Assert.Equal(SlugProblem.Taken, (await With("choice", "survey", "question", "single", "kind")).Problem);   // published only: still taken
        Assert.Equal(SlugProblem.Taken, (await With("status", "survey", "question", "closed")).Problem);
        Assert.Equal(SlugProblem.Taken, (await With("transition", "survey", "question", "close")).Problem);
        Assert.Equal(SlugProblem.OnePerModel, (await With("workflow", "survey", "answer", "answer-flow")).Problem);
        Assert.True((await With("field", "survey", "answer", "due-date")).Available);
        Assert.True((await With("model", "erm", null, "poll")).Available);

        Assert.True((await Check("model", "survey", null, "poll")).Available);   // without drafts only the published siblings count
    }

    [Fact]
    public void The_address_inputs_are_read_from_the_grid_filters()
    {
        var grid = GridRequest.FromQuery(new Dictionary<string, string?>
        {
            ["f.kind"] = "eq:field", ["f.module"] = "survey", ["f.model"] = "opt:question", ["f.slug"] = "eq: due-date ", ["f.taken"] = "eq:a, b", ["f.parent"] = "eq:",
        });
        var q = SlugAvailableProvider.QueryOf(new GridDataRequest(grid, "en", [], null, new Dictionary<string, string?>()));
        Assert.Equal("field", q.Kind);
        Assert.Equal("survey", q.Module);
        Assert.Equal("question", q.Model);
        Assert.Equal("due-date", q.Slug);
        Assert.Null(q.Parent);
        Assert.Equal(["a", "b"], q.Taken!);
        var row = SlugAvailableProvider.Row(new SlugCheck("due-date", false, "due-date-2", SlugProblem.Taken), "fa");
        Assert.False((bool)row["available"]!);
        Assert.Equal("due-date-2", row["suggestion"]);
        Assert.Equal("taken", row["problem"]);
        Assert.Equal(new SlugCheck("x", false, null, SlugProblem.Taken).Message.Fa, row["message"]);
    }
}
