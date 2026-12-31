using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1200: the parts of a definition at a pointer carry type, both languages, the problem under them and the links of the editor; every problem of the kind's validator is listed by pointer.</summary>
public sealed class DefinitionEditorRowsTests
{
    private const string User = "tester";
    private const string Ref = "core:form:x";

    private static Dictionary<string, Dictionary<string, object?>> ByIndex(IEnumerable<object> rows)
        => rows.Cast<Dictionary<string, object?>>().ToDictionary(r => (string)r["index"]!);

    [Fact]
    public void A_part_shows_its_type_its_two_languages_side_by_side_and_the_link_that_fits_it()
    {
        var root = JsonNode.Parse("""{"title":{"en":"Item","fa":"مورد"},"columns":5,"fields":[{"name":"a"}],"warnOnLeave":true,"note":"n"}""");
        IReadOnlyList<DefinitionFieldError> problems = [new("/columns", "range", "Def_Err_Range", "columns is 1 or 2."), new("/fields/0/name", "duplicate", "Def_Err_Duplicate", "twice")];
        var rows = ByIndex(DefinitionPayloadGridProvider.Rows(Ref, "/", root, problems));

        Assert.Equal((DefinitionValueTypes.Texts, "Item", "مورد"), ((string)rows["title"]["type"]!, (string)rows["title"]["en"]!, (string)rows["title"]["fa"]!));
        Assert.Equal("/title", rows["title"]["path"]);
        Assert.StartsWith("/f/designer-set-text?", (string)rows["title"]["editUrl"]!);
        Assert.Equal("", rows["title"]["openUrl"]);

        Assert.Equal("columns is 1 or 2.", rows["columns"]["problem"]);
        Assert.NotEqual("columns is 1 or 2.", ByIndex(DefinitionPayloadGridProvider.Rows(Ref, "/", root, problems, persian: true))["columns"]["problem"]);
        Assert.EndsWith("&type=number", (string)rows["columns"]["editUrl"]!);
        Assert.EndsWith("&type=yes-no", (string)rows["warnOnLeave"]["editUrl"]!);
        Assert.EndsWith("&type=text", (string)rows["note"]["editUrl"]!);

        Assert.Equal(DefinitionValueTypes.List, rows["fields"]["type"]);
        Assert.Equal("/fields/0/name: twice", rows["fields"]["problem"]);                        // a problem under the row is shown with its pointer
        Assert.Equal("/p/definition-editor?ref=core%3Aform%3Ax&pointer=%2Ffields", rows["fields"]["openUrl"]);
        Assert.Equal("", rows["fields"]["editUrl"]);                                              // a list of parts is opened, its JSON is behind its own button
        Assert.StartsWith("/f/designer-set-value?", (string)rows["fields"]["jsonUrl"]!);
        Assert.Equal("core:form:x|/|fields", rows["fields"]["rowId"]);                            // the designer columns stay
        Assert.Equal("""[{"name":"a"}]""", rows["fields"]["json"]);
    }

    [Fact]
    public void The_items_of_a_list_are_rows_and_a_single_value_has_none()
    {
        var root = JsonNode.Parse("""{"fields":[{"name":"a","label":{"en":"A","fa":"آ"}},{"name":"b"}]}""");
        var rows = ByIndex(DefinitionPayloadGridProvider.Rows(Ref, "/fields", JsonPointer.Resolve(root, "/fields"), []));
        Assert.Equal(new[] { "0", "1" }, rows.Keys.Order());
        Assert.Equal(("a", "/fields/0", DefinitionValueTypes.Object), ((string)rows["0"]["summary"]!, (string)rows["0"]["path"]!, (string)rows["0"]["type"]!));
        Assert.Equal("/p/definition-editor?ref=core%3Aform%3Ax&pointer=%2Ffields%2F0", rows["0"]["openUrl"]);
        Assert.Empty(DefinitionPayloadGridProvider.Rows(Ref, "/fields/0/name", JsonPointer.Resolve(root, "/fields/0/name"), []));
    }

    [Fact]
    public void Every_problem_of_the_kind_is_listed_with_its_pointer_and_a_way_to_reach_it()
    {
        var services = new ServiceCollection().AddSingleton<IDefinitionPart>(new FormDefinitionPart()).BuildServiceProvider();
        var payload = """{"id":"x","title":{"en":"X","fa":"ایکس"},"action":"/x","columns":5,"fields":[{"name":"tag","label":{"en":"Tag","fa":"تگ"}},{"name":"tag","label":{"en":"Tag","fa":"تگ"}}],"submitLabel":{"en":"Save","fa":"ذخیره"}}""";

        var problems = DefinitionEditorProblems.Of(services, "form", payload);
        Assert.Contains(problems, p => p.Pointer == "/fields/1/name" && p.Code == "duplicate");
        Assert.Contains(problems, p => p.Pointer == "/columns");

        var rows = DefinitionProblemsGridProvider.Rows(Ref, JsonNode.Parse(payload), problems).Cast<Dictionary<string, object?>>().ToList();
        var duplicate = rows.Single(r => (string)r["pointer"]! == "/fields/1/name");
        Assert.Equal("/p/definition-editor?ref=core%3Aform%3Ax&pointer=%2Ffields%2F1", duplicate["openUrl"]);
        Assert.Contains("/f/designer-set-scalar?", (string)duplicate["editUrl"]!);

        var unknown = DefinitionEditorProblems.Of(services, "nothing", "{}");
        Assert.Equal(("/", "unknown-kind"), (unknown.Single().Pointer, unknown.Single().Code));
        Assert.Equal("", DefinitionProblemsGridProvider.Rows(Ref, null, unknown).Cast<Dictionary<string, object?>>().Single()["editUrl"]);
    }

    [Fact]
    public async Task The_parts_provider_reads_the_published_version_and_marks_a_problem_of_the_kind()
    {
        var w = new DefinitionTestWorld();
        var (service, _, _) = w.NewService();
        var created = await service.CreateAsync(DefinitionTestWorld.CreateForm("rows.form"), User);
        var draft = await service.GetDraftAsync(created.Value!.Summary.Id);
        Assert.True((await service.PublishAsync(created.Value.Summary.Id, draft.Value!.Info.Revision, User)).Success);

        var services = new ServiceCollection().AddSingleton<IDefinitionService>(service).AddSingleton<IDefinitionPart>(new FormDefinitionPart()).BuildServiceProvider();
        var provider = new DefinitionPayloadGridProvider(services.GetRequiredService<IServiceScopeFactory>());
        var request = new GridDataRequest(new GridRequest(1, 50, [], [new GridFilter("ref", "eq", "core:form:rows.form"), new GridFilter("pointer", "eq", "/")], null), "en", ["SystemAdmin"], User,
            new Dictionary<string, string?>());

        var (items, total) = await provider.QueryAsync(request, CancellationToken.None);
        var rows = ByIndex(items);
        Assert.Equal(total, rows.Count);
        Assert.Equal(("Item", "مورد"), ((string)rows["title"]["en"]!, (string)rows["title"]["fa"]!));
        Assert.All(rows.Values, r => Assert.Equal("", r["problem"]));                            // the shipped test form is valid
    }
}
