using System.Text.Json.Nodes;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1202: the generic definition editor is definitions only. Its page reads the four editor data sources, its buttons run actions that exist, every action runs an operation of the catalog,
/// every form it opens exists, and every text is in English and Persian.
/// </summary>
public sealed class DefinitionEditorPageTests
{
    private static readonly string Root = FindSystem();

    private static string FindSystem()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "PEMS.Persistence", "Definitions"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "PEMS.Persistence", "Definitions", "System");
    }

    // SCRUM-1313: by kind and key, its own file or its container
    private static JsonObject Read(string kind, string key) => PEMS.Tests.TestSupport.ShippedDefinitions.Load(kind, key, Root);
    private static bool Exists(string kind, string key) => PEMS.Tests.TestSupport.ShippedDefinitions.Exists(kind, key, Root);

    private static IEnumerable<JsonObject> Instances() => Read("page", "definition-editor")["payload"]!["regions"]!.AsObject().SelectMany(r => r.Value!.AsArray()).Select(i => i!.AsObject());

    [Fact]
    public void The_page_shows_the_parts_the_schema_the_problems_and_the_shipped_difference()
    {
        var sources = Instances().Where(i => (string)i["component"]! == "data-grid")
            .Select(i => ((string)i.Opts()["url"]!).Split('?')[0].Replace("/d/", "")).ToList();
        Assert.Equal(new[] { "definition-payload-grid", "definition-schema-grid", "definition-problems-grid", "definition-upstream-grid" }, sources);
        Assert.All(sources, s => Assert.True(Exists("data-source", s), s));
    }

    [Theory]
    [InlineData("definition-editor-validate", "Definition", "Validate")]
    [InlineData("definition-editor-publish", "Definition", "Publish")]
    [InlineData("definition-editor-discard", "Definition", "DiscardDraft")]
    [InlineData("definition-reset-shipped", "Definition", "ResetToShipped")]
    [InlineData("definition-edit-json", "Definition", "SaveDraft")]
    [InlineData("designer-set-text", "Designer", "SetText")]
    [InlineData("designer-set-scalar", "Designer", "SetScalar")]
    [InlineData("designer-set-value", "Designer", "SetValue")]
    [InlineData("designer-part", "Designer", "SavePart")]
    public void Each_action_runs_an_operation_of_the_catalog_and_returns_to_the_editor(string action, string model, string operation)
    {
        var payload = Read("action", action)["payload"]!;
        Assert.Equal((model, operation), ((string)payload["parameters"]!["service"]!, (string)payload["parameters"]!["action"]!));
        var registered = PEMS.Web.Definitions.OperationCatalog.Scan(typeof(PEMS.Application.Common.PemsOperationAttribute).Assembly).Get(model, operation);
        Assert.NotNull(registered);
        var parameters = registered!.Method.GetParameters().Select(p => p.Name).ToHashSet();
        Assert.All(payload["parameters"]!["args"]!.AsObject().Select(a => a.Key), a => Assert.Contains(a, parameters));
        Assert.StartsWith("/p/definition-editor?ref=", (string)payload["redirect"]!);
    }

    [Fact]
    public void The_buttons_run_actions_and_open_forms_that_exist()
    {
        foreach (var i in Instances().Where(i => (string)i["component"]! == "action-button"))
            Assert.True(Exists("action", (string)i.Opts()["action"]!), (string)i.Opts()["action"]!);
        foreach (var href in Instances().Where(i => (string)i["component"]! == "button").Select(i => (string)i.Opts()["href"]!).Where(h => h.StartsWith("/f/")))
            Assert.True(Exists("form", href[3..].Split('?')[0]), href);
        foreach (var form in new[] { "definition-edit-json", "designer-set-text", "designer-set-scalar", "designer-set-value", "designer-part" })
            Assert.Equal(form, (string)Read("form", form)["payload"]!["actionKey"]!);
    }

    [Fact]
    public void Every_text_of_the_editor_is_in_english_and_persian()
    {
        var files = new[] { ("page", "definition-editor"), ("form", "definition-edit-json"), ("form", "designer-set-text"), ("form", "designer-set-scalar"), ("form", "designer-part"), ("action", "designer-part"), ("action", "definition-reset-shipped"),
            ("action", "designer-set-text"), ("action", "designer-set-scalar"), ("action", "definition-edit-json") };
        foreach (var (kind, key) in files)
            Walk(Read(kind, key), key);

        static void Walk(JsonNode? node, string where)
        {
            switch (node)
            {
                case JsonObject o when o.ContainsKey("en") || o.ContainsKey("fa"):
                    Assert.False(string.IsNullOrWhiteSpace((string?)o["en"]), where + ": en");
                    Assert.False(string.IsNullOrWhiteSpace((string?)o["fa"]), where + ": fa");
                    break;
                case JsonObject o:
                    foreach (var p in o) Walk(p.Value, where);
                    break;
                case JsonArray a:
                    foreach (var item in a) Walk(item, where);
                    break;
            }
        }
    }
}
